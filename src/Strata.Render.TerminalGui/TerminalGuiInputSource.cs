using Strata.Interaction;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using IInputSource = Strata.Interaction.IInputSource;

namespace Strata.Render.TerminalGui;

/// <summary>
/// The live terminal input source the Phase 6 re-scope deferred to Phase 7. Adapts Terminal.Gui v2
/// keystrokes into Strata <see cref="HostEvent.Key"/>s and pushes them onto an
/// <see cref="IInputSource"/>, so the existing <c>InteractionHost</c> dispatcher,
/// <c>FocusController</c>, and <c>SelectionController</c> drive a full-screen app from real
/// keyboard input — the same interaction layer <c>Format-Styled -Interactive</c> drove
/// programmatically.
/// </summary>
/// <remarks>
/// <para>
/// Wire <see cref="HandleKey"/> to a Terminal.Gui <see cref="View.KeyDown"/> event (or call it from
/// a top-level key handler). It translates the key into the closed event-name DSL the
/// <c>command:</c> property and <c>KeyBindingMap</c> already speak — <c>key.j</c>, <c>key.k</c>,
/// <c>key.ArrowDown</c>, <c>key.ctrl+c</c>, <c>key.space</c> — and pushes a
/// <see cref="HostEvent.Key"/> carrying an equivalent <see cref="ConsoleKeyInfo"/>.
/// </para>
/// <para>
/// The naming mirrors the conventions already used across the interaction tests and samples:
/// a printable letter becomes its lowercase form (<c>key.j</c>); cursor keys become
/// <c>key.ArrowUp/Down/Left/Right</c>; space becomes <c>key.space</c>; modifiers prefix the key
/// (<c>key.ctrl+c</c>, <c>key.alt+x</c>, <c>key.ctrl+ArrowDown</c>). The dispatcher matches that
/// name against active bindings.
/// </para>
/// <para>
/// Named keys also carry Shift (<c>key.shift+tab</c>, <c>key.shift+ArrowUp</c>); a letter never
/// does, so a binding fires regardless of caps state, and other printable characters already say it
/// (<c>!</c>, not <c>shift+1</c>). Modifier order is fixed: <c>ctrl+</c>, <c>alt+</c>, <c>shift+</c>.
/// Further named keys: <c>backspace</c>, <c>delete</c>, <c>insert</c>, <c>home</c>, <c>end</c>,
/// <c>pageup</c>, <c>pagedown</c>, <c>f1</c>–<c>f12</c>.
/// </para>
/// <para>
/// Subscribers run synchronously inside <see cref="HandleKey"/>; call it on the Terminal.Gui
/// application's thread (where key events arrive), one call at a time.
/// </para>
/// </remarks>
public sealed class TerminalGuiInputSource : IInputSource, IDisposable
{
    private readonly InputSource _inner = new();

    /// <inheritdoc/>
    public IObservable<HostEvent> Events => _inner.Events;

    /// <summary>
    /// Translate a Terminal.Gui keystroke into a Strata <see cref="HostEvent.Key"/> and push it onto
    /// the input stream. Returns the event name pushed (e.g. <c>key.j</c>), or <see langword="null"/>
    /// if the key carried no mappable token (in which case nothing is pushed).
    /// </summary>
    /// <param name="key">The Terminal.Gui key, as a <see cref="View.KeyDown"/> handler receives it.</param>
    /// <returns>The event name pushed, or <see langword="null"/> when nothing was pushed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The source has been disposed.</exception>
    public string? HandleKey(Key key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var token = Token(key, out var named);
        if (token is null)
        {
            return null;
        }

        var name = "key." + Prefix(key, named) + token;
        _inner.Push(new HostEvent.Key(name, ToConsoleKeyInfo(key, token)));
        return name;
    }

    private static string Prefix(Key key, bool named)
    {
        // Modifier order is fixed (ctrl, alt, shift) so a given chord always yields one stable name.
        var prefix = string.Empty;
        if (key.IsCtrl)
        {
            prefix += "ctrl+";
        }

        if (key.IsAlt)
        {
            prefix += "alt+";
        }

        if (named && key.IsShift)
        {
            prefix += "shift+";
        }

        return prefix;
    }

    private static string? Token(Key key, out bool named)
    {
        named = true;

        // Named keys first; their event tokens match the interaction layer's existing conventions.
        // Compare the base key: the modifier bits would otherwise make Ctrl+Down or Shift+Tab match
        // nothing and be dropped.
        switch (BaseCode(key))
        {
            case KeyCode.CursorUp:
                return "ArrowUp";
            case KeyCode.CursorDown:
                return "ArrowDown";
            case KeyCode.CursorLeft:
                return "ArrowLeft";
            case KeyCode.CursorRight:
                return "ArrowRight";
            case KeyCode.Space:
                return "space";
            case KeyCode.Enter:
                return "enter";
            case KeyCode.Esc:
                return "esc";
            case KeyCode.Tab:
                return "tab";
            case KeyCode.Backspace:
                return "backspace";
            case KeyCode.Delete:
                return "delete";
            case KeyCode.Insert:
                return "insert";
            case KeyCode.Home:
                return "home";
            case KeyCode.End:
                return "end";
            case KeyCode.PageUp:
                return "pageup";
            case KeyCode.PageDown:
                return "pagedown";
            case >= KeyCode.F1 and <= KeyCode.F12:
                return "f" + (1 + (BaseCode(key) - KeyCode.F1));
        }

        named = false;

        // A-Z letter keys (including chords like Ctrl+C, where AsRune collapses to a control rune)
        // map by their key code so "key.ctrl+c" resolves the same as a bare "key.c". The base letter
        // is the char-mask portion of the key code; modifiers live in the high bits.
        var letter = (uint)(key.KeyCode & KeyCode.CharMask);
        if (letter is >= (uint)KeyCode.A and <= (uint)KeyCode.Z)
        {
            return char.ToLowerInvariant((char)letter).ToString();
        }

        // Other printable characters (digits, punctuation, any script, emoji outside the BMP) become
        // their lowercase form.
        var rune = key.AsRune;
        if (rune.Value != 0 && !System.Text.Rune.IsControl(rune))
        {
            return System.Text.Rune.ToLowerInvariant(rune).ToString();
        }

        return null;
    }

    private static KeyCode BaseCode(Key key)
        => key.KeyCode & ~(KeyCode.ShiftMask | KeyCode.CtrlMask | KeyCode.AltMask);

    private static ConsoleKeyInfo ToConsoleKeyInfo(Key key, string token)
    {
        var keyChar = token.Length == 1 ? token[0] : '\0';
        var consoleKey = BaseCode(key) switch
        {
            KeyCode.CursorUp => ConsoleKey.UpArrow,
            KeyCode.CursorDown => ConsoleKey.DownArrow,
            KeyCode.CursorLeft => ConsoleKey.LeftArrow,
            KeyCode.CursorRight => ConsoleKey.RightArrow,
            KeyCode.Space => ConsoleKey.Spacebar,
            KeyCode.Enter => ConsoleKey.Enter,
            KeyCode.Esc => ConsoleKey.Escape,
            KeyCode.Tab => ConsoleKey.Tab,
            KeyCode.Backspace => ConsoleKey.Backspace,
            KeyCode.Delete => ConsoleKey.Delete,
            KeyCode.Insert => ConsoleKey.Insert,
            KeyCode.Home => ConsoleKey.Home,
            KeyCode.End => ConsoleKey.End,
            KeyCode.PageUp => ConsoleKey.PageUp,
            KeyCode.PageDown => ConsoleKey.PageDown,
            >= KeyCode.F1 and <= KeyCode.F12 => ConsoleKey.F1 + (int)(BaseCode(key) - KeyCode.F1),
            _ => keyChar is >= 'a' and <= 'z' ? ConsoleKey.A + (keyChar - 'a') : default,
        };

        return new ConsoleKeyInfo(keyChar, consoleKey, key.IsShift, key.IsAlt, key.IsCtrl);
    }

    /// <summary>Complete the underlying stream and release subscribers.</summary>
    public void Dispose() => _inner.Dispose();
}
