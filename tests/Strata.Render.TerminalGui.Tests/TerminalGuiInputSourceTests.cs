using Strata.Core;
using Strata.Css;
using Strata.Interaction;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Strata.Render.TerminalGui.Tests;

public sealed class TerminalGuiInputSourceTests
{
    [Theory]
    [InlineData(KeyCode.J, "key.j")]
    [InlineData(KeyCode.K, "key.k")]
    [InlineData(KeyCode.X, "key.x")]
    [InlineData(KeyCode.CursorDown, "key.ArrowDown")]
    [InlineData(KeyCode.CursorUp, "key.ArrowUp")]
    [InlineData(KeyCode.CursorLeft, "key.ArrowLeft")]
    [InlineData(KeyCode.CursorRight, "key.ArrowRight")]
    [InlineData(KeyCode.Space, "key.space")]
    public void Maps_keys_to_the_interaction_event_name_dsl(KeyCode code, string expected)
    {
        using var source = new TerminalGuiInputSource();
        string? observed = null;
        using var _ = source.Events.Subscribe(e => observed = e.Name);

        var name = source.HandleKey(new Key(code));

        name.Should().Be(expected);
        observed.Should().Be(expected);
    }

    [Fact]
    public void Maps_a_ctrl_chord_with_the_ctrl_prefix()
    {
        using var source = new TerminalGuiInputSource();

        var name = source.HandleKey(new Key(KeyCode.C).WithCtrl);

        name.Should().Be("key.ctrl+c");
    }

    [Fact]
    public void Uppercase_letter_maps_to_its_lowercase_event_name()
    {
        using var source = new TerminalGuiInputSource();

        // Shift+j and a bare 'J' both resolve to "key.j" so a binding fires regardless of caps state.
        var name = source.HandleKey(new Key(KeyCode.J).WithShift);

        name.Should().Be("key.j");
    }

    [Fact]
    public void Pushed_event_carries_an_equivalent_console_key_info()
    {
        using var source = new TerminalGuiInputSource();
        HostEvent? observed = null;
        using var _ = source.Events.Subscribe(e => observed = e);

        source.HandleKey(new Key(KeyCode.J));

        observed.Should().BeOfType<HostEvent.Key>();
        var key = (HostEvent.Key)observed!;
        key.Press.KeyChar.Should().Be('j');
        key.Press.Key.Should().Be(ConsoleKey.J);
    }

    [Fact]
    public void Live_keystroke_drives_the_focus_controller_through_the_dispatcher()
    {
        // End-to-end: a real Terminal.Gui key → TerminalGuiInputSource → InteractionHost dispatcher →
        // navigate-down command → FocusController moves focus. This is the live input wiring the
        // Phase 6 re-scope deferred to Phase 7.
        var props = InteractionProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), props)
            .Parse("Table { command: \"navigate-down\" when \"key.j\"; }").Stylesheet;
        var cascade = new Cascade(props);

        var table = new RenderTestNode("Table");
        var rows = new[]
        {
            new RenderTestNode("Row", id: "r0"),
            new RenderTestNode("Row", id: "r1"),
        };
        foreach (var row in rows)
        {
            table.Add(row);
        }

        using var input = new TerminalGuiInputSource();
        var registry = new CommandRegistry();
        var focus = new FocusController(rows);
        SampleCommands.RegisterNavigation(registry, focus);

        using var host = new InteractionHost(input, registry);
        host.Reconcile(table, cascade.Compute(table, sheet));

        focus.Focused.Should().BeNull();

        input.HandleKey(new Key(KeyCode.J));

        focus.Focused.Should().BeSameAs(rows[0]);
    }

    [Fact]
    public void Unmappable_key_pushes_nothing_and_returns_null()
    {
        using var source = new TerminalGuiInputSource();
        var pushed = 0;
        using var _ = source.Events.Subscribe(_ => pushed++);

        var name = source.HandleKey(Key.Empty);

        name.Should().BeNull();
        pushed.Should().Be(0);
    }

    public static IEnumerable<object[]> ModifiedNamedKeys() =>
    [
        [new Key(KeyCode.CursorDown).WithCtrl, "key.ctrl+ArrowDown", ConsoleKey.DownArrow],
        [new Key(KeyCode.Tab).WithShift, "key.shift+tab", ConsoleKey.Tab],
        [new Key(KeyCode.CursorUp).WithShift, "key.shift+ArrowUp", ConsoleKey.UpArrow],
        [new Key(KeyCode.Space).WithCtrl, "key.ctrl+space", ConsoleKey.Spacebar],
        [new Key(KeyCode.Enter).WithAlt, "key.alt+enter", ConsoleKey.Enter],
        [new Key(KeyCode.CursorLeft).WithCtrl.WithAlt.WithShift, "key.ctrl+alt+shift+ArrowLeft", ConsoleKey.LeftArrow],
    ];

    [Theory]
    [MemberData(nameof(ModifiedNamedKeys))]
    public void Named_keys_keep_their_modifiers(Key key, string expected, ConsoleKey consoleKey)
    {
        // Before: the named-key switch compared the whole key code, modifier bits included, so
        // Ctrl+Down, Shift+Tab, Ctrl+Space and Alt+Enter matched nothing and were dropped.
        using var source = new TerminalGuiInputSource();
        HostEvent? observed = null;
        using var _ = source.Events.Subscribe(e => observed = e);

        source.HandleKey(key).Should().Be(expected);
        ((HostEvent.Key)observed!).Press.Key.Should().Be(consoleKey);
    }

    [Theory]
    [InlineData(KeyCode.Backspace, "key.backspace", ConsoleKey.Backspace)]
    [InlineData(KeyCode.Delete, "key.delete", ConsoleKey.Delete)]
    [InlineData(KeyCode.Insert, "key.insert", ConsoleKey.Insert)]
    [InlineData(KeyCode.Home, "key.home", ConsoleKey.Home)]
    [InlineData(KeyCode.End, "key.end", ConsoleKey.End)]
    [InlineData(KeyCode.PageUp, "key.pageup", ConsoleKey.PageUp)]
    [InlineData(KeyCode.PageDown, "key.pagedown", ConsoleKey.PageDown)]
    [InlineData(KeyCode.F1, "key.f1", ConsoleKey.F1)]
    [InlineData(KeyCode.F5, "key.f5", ConsoleKey.F5)]
    [InlineData(KeyCode.F12, "key.f12", ConsoleKey.F12)]
    public void Editing_and_function_keys_have_names(KeyCode code, string expected, ConsoleKey consoleKey)
    {
        using var source = new TerminalGuiInputSource();
        HostEvent? observed = null;
        using var _ = source.Events.Subscribe(e => observed = e);

        source.HandleKey(new Key(code)).Should().Be(expected);
        ((HostEvent.Key)observed!).Press.Key.Should().Be(consoleKey);
    }

    [Fact]
    public void A_character_outside_the_basic_plane_maps_to_itself()
    {
        // Before: the rune was cast to char, so U+1F600 became the private-use U+F600.
        using var source = new TerminalGuiInputSource();

        source.HandleKey(new Key((KeyCode)0x1F600)).Should().Be("key.\U0001F600");
    }

    [Fact]
    public void Shift_never_prefixes_a_letter_or_a_printable_character()
    {
        using var source = new TerminalGuiInputSource();

        source.HandleKey(new Key(KeyCode.J).WithShift).Should().Be("key.j");
        source.HandleKey(new Key((KeyCode)'!')).Should().Be("key.!");
    }
}
