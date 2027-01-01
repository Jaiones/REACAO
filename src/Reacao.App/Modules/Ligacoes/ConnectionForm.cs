using System.Globalization;
using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>
/// Ligação ↔ campos da janela: medidas em mm e f_w em MPa na tela, m e kN/m² no núcleo. As chaves são
/// <c>grupo.campo</c> (por exemplo <c>bolts.rows</c>); o rótulo vem de <c>connections.group.*</c> e <c>connections.field.*</c>.
/// </summary>
internal static class ConnectionForm
{
    /// <summary>Valor dos campos de marcar (chave terminada em <c>.threads</c>).</summary>
    public const string Yes = "1", No = "0";

    public static bool IsFlag(string key) => key.EndsWith(".threads", StringComparison.Ordinal);

    /// <summary>Valores iniciais do tipo, sugeridos pela viga de catálogo (<see cref="ConnectionDefaults"/>).</summary>
    public static SteelConnection Initial(StructuralModel model, string kind, int id, int node, int supporting, int supported, SupportFace face) => kind switch
    {
        "doubleAngle" => ConnectionDefaults.DoubleAngle(model, id, node, supporting, supported, face),
        "endPlate" => ConnectionDefaults.EndPlate(model, id, node, supporting, supported, face),
        "columnBase" => ConnectionDefaults.ColumnBase(model, id, node, supported),
        "splice" => ConnectionDefaults.Splice(model, id, node, supporting, supported),
        _ => ConnectionDefaults.ShearPlate(model, id, node, supporting, supported, face),
    };

    public static IEnumerable<(string Key, string Value)> Flatten(SteelConnection c, CultureInfo culture)
    {
        string Mm(double m) => (m * 1000).ToString("0.##", culture);
        IEnumerable<(string, string)> Plate(string g, ConnectionPlate p) =>
            [($"{g}.t", Mm(p.Thickness)), ($"{g}.w", Mm(p.Width)), ($"{g}.h", Mm(p.Height)), ($"{g}.steel", p.Steel)];
        IEnumerable<(string, string)> Bolts(string g, BoltGroup b) =>
        [
            ($"{g}.d", Mm(b.Diameter)), ($"{g}.grade", b.Grade), ($"{g}.rows", b.Rows.ToString(culture)), ($"{g}.cols", b.Columns.ToString(culture)),
            ($"{g}.pitch", Mm(b.Pitch)), ($"{g}.gauge", Mm(b.Gauge)), ($"{g}.edge", Mm(b.EdgeDistance)), ($"{g}.end", Mm(b.EndDistance)),
            ($"{g}.threads", b.ThreadsInShearPlane ? Yes : No),
        ];
        IEnumerable<(string, string)> Weld(string g, FilletWeld w) =>
            [($"{g}.leg", Mm(w.Leg)), ($"{g}.length", Mm(w.Length)), ($"{g}.fw", (w.ElectrodeStrength / 1000).ToString("0.##", culture))];
        return c switch
        {
            ShearPlateConnection s => Plate("plate", s.Plate).Concat(Bolts("bolts", s.Bolts)).Concat(Weld("weld", s.Weld)),
            DoubleAngleConnection a =>
            [
                ("angles.legBeam", Mm(a.Angles.LegOnBeam)), ("angles.legSupport", Mm(a.Angles.LegOnSupport)), ("angles.t", Mm(a.Angles.Thickness)),
                ("angles.length", Mm(a.Angles.Length)), ("angles.steel", a.Angles.Steel), .. Bolts("beamBolts", a.BeamBolts), .. Bolts("supportBolts", a.SupportBolts),
            ],
            EndPlateConnection e => Plate("plate", e.Plate).Concat(Bolts("bolts", e.Bolts)).Concat(Weld("flangeWeld", e.FlangeWeld)).Concat(Weld("webWeld", e.WebWeld)),
            // Base: braço e dente em branco = o cálculo deduz o braço / sem dente.
            ColumnBaseConnection b =>
            [
                ("base.type", b.Type.ToString(culture)), ("base.anchors", b.Anchors.ToString(culture)), ("base.d", Mm(b.AnchorDiameter)),
                ("base.a1", Mm(b.A1)), ("base.a2", Mm(b.A2)), ("base.tp", Mm(b.PlateThickness)), ("base.plateSteel", b.PlateSteel),
                ("base.anchorSteel", b.AnchorSteel), ("base.fck", (b.Fck / 1000).ToString("0.##", culture)),
                ("base.ratio", b.ConcreteAreaRatio.ToString("0.##", culture)), ("base.arm", b.AnchorArm is { } arm ? Mm(arm) : ""),
                ("base.weldLeg", Mm(b.WeldLeg)),
                ("lug.depth", b.ShearLug is { } l ? Mm(l.Depth) : ""), ("lug.w", b.ShearLug is { } w ? Mm(w.Width) : ""),
                ("lug.t", b.ShearLug is { } t ? Mm(t.Thickness) : ""),
            ],
            SpliceConnection x => Plate("flangePlate", x.FlangePlate).Concat(Bolts("flangeBolts", x.FlangeBolts))
                .Concat(Plate("webPlate", x.WebPlate)).Concat(Bolts("webBolts", x.WebBolts)),
            _ => [],
        };
    }

    /// <summary>Monta a ligação a partir dos campos; número inválido ou medida recusada lança <see cref="ArgumentException"/>.</summary>
    /// <param name="invalid">Mensagem do valor inválido (campo, texto), no idioma da tela.</param>
    public static SteelConnection Build(string kind, int id, int node, int supporting, int supported, SupportFace face, IReadOnlyDictionary<string, string> v,
        Func<string, string, string>? invalid = null)
    {
        double Num(string key)
        {
            var text = v.TryGetValue(key, out var t) ? t.Trim().Replace(',', '.') : "";
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x)
                ? x : throw new ArgumentException(invalid?.Invoke(key, text) ?? $"Valor inválido em {key}: \"{text}\".");
        }

        double M(string key) => Num(key) / 1000;
        bool Blank(string key) => !v.TryGetValue(key, out var t) || string.IsNullOrWhiteSpace(t);
        int Int(string key) => Num(key) is var x && x == Math.Floor(x) ? (int)x : throw new ArgumentException($"{key} precisa ser inteiro.");
        string Text(string key) => v.TryGetValue(key, out var t) ? t.Trim() : "";
        ConnectionPlate Plate(string g) => new(M($"{g}.t"), M($"{g}.w"), M($"{g}.h"), Text($"{g}.steel"));
        BoltGroup Bolts(string g) => new(M($"{g}.d"), Text($"{g}.grade"), Int($"{g}.rows"), Int($"{g}.cols"), M($"{g}.pitch"), M($"{g}.gauge"),
            M($"{g}.edge"), M($"{g}.end"), Text($"{g}.threads") != No);
        FilletWeld Weld(string g) => new(M($"{g}.leg"), M($"{g}.length"), Num($"{g}.fw") * 1000);
        return kind switch
        {
            "doubleAngle" => new DoubleAngleConnection(id, node, supporting, supported, face,
                new AngleCleat(M("angles.legBeam"), M("angles.legSupport"), M("angles.t"), M("angles.length"), Text("angles.steel")),
                Bolts("beamBolts"), Bolts("supportBolts")),
            "endPlate" => new EndPlateConnection(id, node, supporting, supported, face, Plate("plate"), Bolts("bolts"), Weld("flangeWeld"), Weld("webWeld")),
            "columnBase" => new ColumnBaseConnection(id, node, supported, Int("base.type"), Int("base.anchors"), M("base.d"), M("base.a1"), M("base.a2"),
                M("base.tp"), Text("base.plateSteel"), Text("base.anchorSteel"), Num("base.fck") * 1000, Num("base.ratio"))
            {
                AnchorArm = Blank("base.arm") ? null : M("base.arm"),
                WeldLeg = M("base.weldLeg"),
                ShearLug = Blank("lug.depth") && Blank("lug.w") && Blank("lug.t") ? null : new ShearLug(M("lug.depth"), M("lug.w"), M("lug.t")),
            },
            "splice" => new SpliceConnection(id, node, supporting, supported, Plate("flangePlate"), Bolts("flangeBolts"), Plate("webPlate"), Bolts("webBolts")),
            _ => new ShearPlateConnection(id, node, supporting, supported, face, Plate("plate"), Bolts("bolts"), Weld("weld")),
        };
    }
}
