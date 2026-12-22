using System.Globalization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Peça composta de madeira no inspetor da barra (formato 40, ADR 0264; NBR 7190-1:2022, 6.7.2 e 6.8.2): viga composta
/// por camadas ou coluna de peças afastadas, elemento de ligação, espaçamentos e espaçadores. Só na barra de madeira,
/// uma por vez. A conferência dos valores é a do registro (<see cref="MemberTimberBuiltUp.Validate"/>).
/// </summary>
public sealed partial class PropertiesPaneViewModel
{
    private EditCommand SetBuiltUp(int member, MemberTimberBuiltUp? value) => new("edit.setTimberBuiltUp", d =>
    {
        var list = d.TimberBuiltUps.RemoveAll(b => b.Member == member);
        return d with { TimberBuiltUps = value is null ? list : list.Add(value) };
    }, member);

    /// <summary>Grava se o registro passa na conferência; senão devolve o primeiro problema.</summary>
    private string? TrySetBuiltUp(int member, MemberTimberBuiltUp value) =>
        value.Validate() is [var error, ..] ? error : Run(SetBuiltUp(member, value)) ? null : _l["properties.error.number"];

    /// <summary>Início de uma peça nova pela seção da barra: viga em duas camadas de meia altura, coluna com duas peças.</summary>
    private static MemberTimberBuiltUp DefaultBuiltUp(Member m, TimberBuiltUpKind kind)
    {
        var (b, h) = m.Section.Bounds is { } s
            ? (Math.Min(s.YMax - s.YMin, s.ZMax - s.ZMin), Math.Max(s.YMax - s.YMin, s.ZMax - s.ZMin))
            : (0.06, 0.16);
        var bolt = new TimberFastener(TimberFastenerType.Bolt, 0.012, 400_000);
        return kind == TimberBuiltUpKind.Beam
            ? new MemberTimberBuiltUp(m.Id, kind, [new TimberLayer(b, h / 2), new TimberLayer(b, h / 2)], bolt)
            : new MemberTimberBuiltUp(m.Id, kind, [new TimberLayer(b / 2, h)], bolt) { Pieces = 2, Gap = b / 2, SpacerSpacing = 0.5, Interposed = true };
    }

    private void AddTimberBuiltUpFields(Member m)
    {
        if (m.Material.Kind != MaterialKind.Timber)
            return;
        var c = _l.Culture;
        var id = m.Id;
        var current = _document.TimberBuiltUps.FirstOrDefault(b => b.Member == id);
        Fields.Add(new HeaderField(_l["timber.builtUp.header"]));
        Fields.Add(new ChoiceField(_l["timber.builtUp"], new Choice<object>[]
            {
                new(_l["timber.builtUp.none"], "none"),
                new(_l["timber.builtUp.Beam"], TimberBuiltUpKind.Beam),
                new(_l["timber.builtUp.SpacedColumn"], TimberBuiltUpKind.SpacedColumn),
            }, current?.Kind ?? (object)"none", v =>
            {
                if (v is TimberBuiltUpKind k)
                {
                    if (current?.Kind != k)
                        Run(SetBuiltUp(id, DefaultBuiltUp(m, k)));
                }
                else if (current is not null)
                    Run(SetBuiltUp(id, null));
            }));
        if (current is null)
            return;

        string Cm(double v) => (v * 100).ToString("0.##", c);
        Func<string, string?> Length(Func<double, MemberTimberBuiltUp> set, bool optional = false) => text =>
        {
            if (optional && string.IsNullOrWhiteSpace(text))
                return TrySetBuiltUp(id, set(double.NaN));
            return Number(text, out var cm) is { } error ? error : TrySetBuiltUp(id, set(cm / 100));
        };
        double? Opt(double v) => double.IsNaN(v) ? null : v;

        Fields.Add(new TextField(_l[current.Kind == TimberBuiltUpKind.Beam ? "timber.layers.beam" : "timber.layers.column"],
            string.Join("; ", current.Layers.Select(l => $"{Cm(l.B)}x{Cm(l.H)}")), "", text =>
            {
                var layers = new List<TimberLayer>();
                foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var bh = part.ToLowerInvariant().Replace('×', 'x').Split('x', StringSplitOptions.TrimEntries);
                    if (bh.Length != 2 || Number(bh[0], out var b) is not null || Number(bh[1], out var h) is not null)
                        return _l["timber.layers.format"];
                    layers.Add(new TimberLayer(b / 100, h / 100));
                }

                return TrySetBuiltUp(id, current with { Layers = layers });
            }, "cm"));

        var f = current.Fastener;
        Fields.Add(new ChoiceField(_l["timber.fastener"],
            Enum.GetValues<TimberFastenerType>().Select(t => new Choice<object>(_l["timber.fastener." + t], t)), f.Type, v =>
            {
                var t = (TimberFastenerType)v;
                if (t == f.Type)
                    return;
                var next = t == TimberFastenerType.Glued ? new TimberFastener(t, 0, 0)
                    : f.Type == TimberFastenerType.Glued ? new TimberFastener(t, 0.012, 400_000) : f with { Type = t };
                TrySetBuiltUp(id, current with { Fastener = next });
            }));
        if (f.Type != TimberFastenerType.Glued)
        {
            Fields.Add(new TextField(_l["timber.diameter"], (f.Diameter * 1000).ToString("0.##", c), "", text =>
                Number(text, out var mm) is { } e ? e : TrySetBuiltUp(id, current with { Fastener = f with { Diameter = mm / 1000 } }), "mm"));
            Fields.Add(new TextField(_l["timber.fu"], (f.Fu / 1000).ToString("0.#", c), "", text =>
                Number(text, out var mpa) is { } e ? e : TrySetBuiltUp(id, current with { Fastener = f with { Fu = mpa * 1000 } }), "MPa"));
        }

        if (current.Kind == TimberBuiltUpKind.Beam)
        {
            Fields.Add(new TextField(_l["timber.spacingMin"], current.SpacingMin is { } a ? Cm(a) : "", "",
                Length(v => current with { SpacingMin = Opt(v) }, optional: true), "cm"));
            Fields.Add(new TextField(_l["timber.spacingMax"], current.SpacingMax is { } z ? Cm(z) : "", "",
                Length(v => current with { SpacingMax = Opt(v) }, optional: true), "cm"));
            return;
        }

        Fields.Add(new ChoiceField(_l["timber.pieces"], new Choice<object>[] { new("2", 2), new("3", 3) }, current.Pieces ?? 2,
            v => TrySetBuiltUp(id, current with { Pieces = (int)v })));
        Fields.Add(new TextField(_l["timber.gap"], current.Gap is { } g ? Cm(g) : "", "",
            Length(v => current with { Gap = Opt(v) }, optional: true), "cm"));
        Fields.Add(new TextField(_l["timber.spacerSpacing"], current.SpacerSpacing is { } s ? Cm(s) : "", "",
            Length(v => current with { SpacerSpacing = Opt(v) }, optional: true), "cm"));
        Fields.Add(new ChoiceField(_l["timber.spacer"], new Choice<object>[]
            {
                new(_l["timber.spacer.interposed"], true),
                new(_l["timber.spacer.plates"], false),
            }, current.Interposed, v => TrySetBuiltUp(id, current with { Interposed = (bool)v })));
    }

    private EditCommand SetJoint(int node, TimberJoint? value) => new("edit.setTimberJoint", d =>
    {
        var list = d.TimberJoints.RemoveAll(j => j.Node == node);
        return d with { TimberJoints = value is null ? list : list.Add(value) };
    }, node);

    private string? TrySetJoint(TimberJoint value) =>
        value.Validate() is [var error, ..] ? error : Run(SetJoint(value.Node, value)) ? null : _l["properties.error.number"];

    /// <summary>
    /// Ligação de madeira no nó (formato 40): por pinos ou por entalhe, entre as barras de madeira que chegam nele. Uma
    /// ligação por nó; a barra que entra no entalhe é a primeira da lista.
    /// </summary>
    private void AddTimberJointFields(int node)
    {
        var members = _document.Members.Values
            .Where(m => m.Material.Kind == MaterialKind.Timber && (m.Start.Id == node || m.End.Id == node)).Select(m => m.Id).Order().ToList();
        if (members.Count < 2)
            return;
        var c = _l.Culture;
        var current = _document.TimberJoints.FirstOrDefault(j => j.Node == node);
        var bolt = new TimberFastener(TimberFastenerType.Bolt, 0.012, 400_000);
        Fields.Add(new HeaderField(_l["timber.joint.header"]));
        Fields.Add(new ChoiceField(_l["timber.joint"], new Choice<object>[]
            {
                new(_l["timber.joint.none"], "none"),
                new(_l["timber.joint.Dowel"], TimberJointKind.Dowel),
                new(_l["timber.joint.Notch"], TimberJointKind.Notch),
            }, current?.Kind ?? (object)"none", v =>
            {
                if (v is not TimberJointKind k)
                {
                    if (current is not null)
                        Run(SetJoint(node, null));
                    return;
                }

                if (current?.Kind == k)
                    return;
                var id = current?.Id ?? _document.TimberJoints.Select(j => j.Id).DefaultIfEmpty(0).Max() + 1;
                var joint = new TimberJoint(id, node, members, k);
                Run(SetJoint(node, k == TimberJointKind.Dowel
                    ? joint with { Fastener = bolt, Count = 2, T1 = 0.06 }
                    : joint with { Depth = 0.03, Heel = 0.15 }));
            }));
        if (current is null)
            return;

        string Cm(double? v) => v is { } x ? (x * 100).ToString("0.##", c) : "";
        Func<string, string?> Length(Func<double?, TimberJoint> set, bool optional = false) => text =>
            optional && string.IsNullOrWhiteSpace(text) ? TrySetJoint(set(null))
            : Number(text, out var cm) is { } error ? error : TrySetJoint(set(cm / 100));

        if (current.Kind == TimberJointKind.Notch)
        {
            Fields.Add(new ChoiceField(_l["timber.joint.entering"], members.Select(m => new Choice<object>(_l.Format("properties.member", m), m)),
                current.Members[0], v => TrySetJoint(current with { Members = [(int)v, .. members.Where(m => m != (int)v)] })));
            Fields.Add(new TextField(_l["timber.joint.depth"], Cm(current.Depth), "", Length(v => current with { Depth = v }), "cm"));
            Fields.Add(new TextField(_l["timber.joint.heel"], Cm(current.Heel), "", Length(v => current with { Heel = v }), "cm"));
            return;
        }

        var f = current.Fastener ?? bolt;
        Fields.Add(new ChoiceField(_l["timber.fastener"], Enum.GetValues<TimberFastenerType>().Where(t => t != TimberFastenerType.Glued)
            .Select(t => new Choice<object>(_l["timber.fastener." + t], t)), f.Type,
            v => TrySetJoint(current with { Fastener = f with { Type = (TimberFastenerType)v } })));
        Fields.Add(new TextField(_l["timber.diameter"], (f.Diameter * 1000).ToString("0.##", c), "", text =>
            Number(text, out var mm) is { } e ? e : TrySetJoint(current with { Fastener = f with { Diameter = mm / 1000 } }), "mm"));
        Fields.Add(new TextField(_l["timber.fu"], (f.Fu / 1000).ToString("0.#", c), "", text =>
            Number(text, out var mpa) is { } e ? e : TrySetJoint(current with { Fastener = f with { Fu = mpa * 1000 } }), "MPa"));
        Fields.Add(new TextField(_l["timber.joint.count"], current.Count.ToString(c), "", text =>
            int.TryParse(text.Trim(), out var n) ? TrySetJoint(current with { Count = n }) : _l["properties.error.number"]));
        Fields.Add(new ChoiceField(_l["timber.joint.planes"], new Choice<object>[] { new("1", 1), new("2", 2) }, current.ShearPlanes,
            v => TrySetJoint(current with { ShearPlanes = (int)v, T2 = (int)v == 2 ? current.T2 ?? current.T1 : null })));
        Fields.Add(new ChoiceField(_l["timber.joint.predrilled"],
            new Choice<object>[] { new(_l["timber.joint.yes"], true), new(_l["timber.joint.no"], false) }, current.Predrilled,
            v => TrySetJoint(current with { Predrilled = (bool)v })));
        Fields.Add(new TextField(_l["timber.joint.t1"], Cm(current.T1), "", Length(v => current with { T1 = v }), "cm"));
        if (current.ShearPlanes == 2)
            Fields.Add(new TextField(_l["timber.joint.t2"], Cm(current.T2), "", Length(v => current with { T2 = v }), "cm"));
    }
}
