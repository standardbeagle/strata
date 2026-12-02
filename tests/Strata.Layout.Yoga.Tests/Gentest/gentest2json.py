"""Convert upstream Yoga generated JS tests into Strata CSS fixtures (LTR expectations only).

Each case: nodes (id, parent, css declarations), expected LTR layout per node relative to its
parent, and the list of Yoga setters that Strata's property set cannot express (unmappable).
"""
import json, re, sys, pathlib

src = pathlib.Path(sys.argv[1])
out = pathlib.Path(sys.argv[2])

TEST_RE = re.compile(r"^test\('([^']+)', \(\) => \{\n(.*?)\n\}\);", re.S | re.M)
SET_RE = re.compile(r"^\s*(\w+)\.(set\w+)\((.*)\);\s*$")
INS_RE = re.compile(r"^\s*(\w+)\.insertChild\((\w+), (\d+)\);")
CREATE_RE = re.compile(r"^\s*const (\w+) = Yoga\.Node\.create\(config\);")
EXP_RE = re.compile(r"expect\((\w+)\.getComputed(Left|Top|Width|Height)\(\)\)\.toBe\((-?[\d.]+)\);")

EDGE_PROP = {"Left": "left", "Top": "top", "Right": "right", "Bottom": "bottom", "Start": "left", "End": "right"}


def value(arg):
    arg = arg.strip()
    if arg.startswith('"') and arg.endswith('"'):
        v = arg[1:-1]
        if v.endswith('%'):
            return v
        if v == 'auto':
            return 'auto'
        return None  # max-content, fit-content, stretch
    if arg == 'undefined':
        return None
    try:
        float(arg)
        return arg
    except ValueError:
        return None


def enum_kw(arg, prefix):
    m = re.fullmatch(prefix + r"\.(\w+)", arg.strip())
    if not m:
        return None
    name = m.group(1)
    return re.sub(r"(?<!^)([A-Z])", r"-\1", name).lower()


def convert(setter, args):
    """Return (css declaration or None, unmappable reason or None)."""
    a = [x.strip() for x in re.split(r",(?![^(]*\))", args)] if args else []
    simple = {"setWidth": "width", "setHeight": "height", "setMinWidth": "min-width",
              "setMaxWidth": "max-width", "setMinHeight": "min-height", "setMaxHeight": "max-height",
              "setFlexBasis": "flex-basis", "setFlexGrow": "flex-grow", "setFlexShrink": "flex-shrink"}
    if setter in simple:
        v = value(a[0])
        return (f"{simple[setter]}: {v}", None) if v is not None else (None, f"{setter}({args})")
    if setter == "setPositionType":
        return f"position: {enum_kw(a[0], 'PositionType')}", None
    if setter == "setFlexDirection":
        return f"flex-direction: {enum_kw(a[0], 'FlexDirection')}", None
    if setter == "setJustifyContent":
        return f"justify-content: {enum_kw(a[0], 'Justify')}", None
    if setter == "setAlignItems":
        kw = enum_kw(a[0], 'Align')
        if kw in ("stretch", "flex-start", "center", "flex-end", "baseline"):
            return f"align-items: {kw}", None
        return None, f"setAlignItems({args})"
    if setter in ("setMargin", "setPadding"):
        prop = "margin" if setter == "setMargin" else "padding"
        v = value(a[1])
        if a[0] == "Edge.All" and v is not None:
            return f"{prop}: {v}", None
        return None, f"{setter}({args})"
    if setter == "setPosition":
        edge = a[0].split('.')[1]
        v = value(a[1])
        if edge in EDGE_PROP and v is not None:
            return f"{EDGE_PROP[edge]}: {v}", None
        return None, f"{setter}({args})"
    if setter == "setGap":
        g = {"Gutter.All": "gap", "Gutter.Row": "row-gap", "Gutter.Column": "column-gap"}[a[0]]
        v = value(a[1])
        return (f"{g}: {v}", None) if v is not None else (None, f"setGap({args})")
    if setter == "setDisplay":
        kw = enum_kw(a[0], 'Display')
        return (f"display: {kw}", None) if kw in ("none", "flex") else (None, f"setDisplay({args})")
    if setter == "setFlexWrap" and a[0] == "Wrap.NoWrap":
        return None, None
    if setter == "setAlignContent" and a[0] == "Align.FlexStart":
        return None, None
    if setter == "setBoxSizing" and a[0] == "BoxSizing.BorderBox":
        return None, None
    if setter == "setErrata" and a[0] == "Errata.None":
        return None, None
    if setter == "setBorder" and value(a[1]) == "0":
        return None, None
    return None, f"{setter}({args})"


cases = []
for f in sorted(src.glob("*.test.ts")):
    text = f.read_text()
    for m in TEST_RE.finditer(text):
        name, body = m.group(1), m.group(2)
        ltr, _, _ = body.partition("Direction.RTL")
        nodes, order, unmappable = {}, [], []
        for line in ltr.splitlines():
            if cm := CREATE_RE.match(line):
                nodes[cm.group(1)] = {"id": cm.group(1), "parent": None, "css": []}
                order.append(cm.group(1))
                continue
            if im := INS_RE.match(line):
                nodes[im.group(2)]["parent"] = im.group(1)
                continue
            if "config.set" in line or "setMeasureFunc" in line or "setExperimental" in line:
                if "Errata.None" not in line:
                    unmappable.append(line.strip())
                continue
            if sm := SET_RE.match(line):
                node, setter, args = sm.groups()
                if node not in nodes:
                    unmappable.append(line.strip())
                    continue
                decl, why = convert(setter, args)
                if decl:
                    nodes[node]["css"].append(decl)
                if why:
                    unmappable.append(why)
        expected = {}
        for em in EXP_RE.finditer(ltr):
            expected.setdefault(em.group(1), {})[em.group(2).lower()] = float(em.group(3))
        if "calculateLayout(undefined, undefined" not in ltr:
            unmappable.append("non-default available size: " + re.search(r"calculateLayout\(([^)]*)\)", ltr).group(1))
        avail = re.search(r"calculateLayout\(([^,]*), ([^,]*), Direction\.LTR\)", ltr)
        cases.append({
            "file": f.name.replace(".test.ts", ""),
            "name": name,
            "available": [avail.group(1), avail.group(2)] if avail else None,
            "nodes": [nodes[n] for n in order],
            "expected": expected,
            "unmappable": unmappable,
        })

out.write_text(json.dumps(cases, indent=1))
mappable = [c for c in cases if not c["unmappable"]]
print(f"{len(cases)} cases, {len(mappable)} mappable")
from collections import Counter
reasons = Counter(re.sub(r"\(.*", "", u) for c in cases for u in set(c["unmappable"]))
print(reasons.most_common(30))
by_file = Counter(c["file"] for c in mappable)
print(sorted(by_file.items()))
