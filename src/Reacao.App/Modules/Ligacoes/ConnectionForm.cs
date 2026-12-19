using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>
/// Ligação ↔ campos da janela: medidas em mm e f_w em MPa na tela, m e kN/m² no núcleo. As chaves são
/// <c>grupo.campo</c> (por exemplo <c>bolts.rows</c>); o rótulo vem de <c>connections.group.*</c> e <c>connections.field.*</c>.
/// </summary>
internal static class ConnectionForm
{
    private const string Steel = "ASTM A36";
    private const string Bolt = "ASTM F3125 A325";

    /// <summary>Valor dos campos de marcar (chave terminada em <c>.threads</c>).</summary>
    public const string Yes = "1", No = "0";

    public static bool IsFlag(string key) => key.EndsWith(".threads", StringComparison.Ordinal);

    /// <summary>
    /// Valores iniciais fixos de cada tipo, só para começar (o usuário ajusta).
    /// shortcut: valores fixos; trocar por Reacao.Connections.Design.ConnectionDefaults (frente Ligações) quando entrar.
    /// </summary>
    public static SteelConnection Initial(string kind, int id, int node, int supporting, int supported, SupportFace face)
    {
        var bolts = new BoltGroup(0.019, Bolt, 3, 1, 0.075, 0, 0.04, 0.04);
        var weld = new FilletWeld(0.006, 0.23, 485_000);
        return kind switch
        {
            "doubleAngle" => new DoubleAngleConnection(id, node, supporting, supported, face, new AngleCleat(0.076, 0.076, 0.008, 0.23, Steel),
                bolts with { EndDistance = 0.035 }, bolts with { Gauge = 0.14, EndDistance = 0.035 }),
            "endPlate" => new EndPlateConnection(id, node, supporting, supported, face, new ConnectionPlate(0.016, 0.2, 0.3, Steel),
                new BoltGroup(0.016, Bolt, 2, 2, 0.15, 0.1, 0.04, 0.04), weld with { Length = 0.18 }, weld),
            _ => new ShearPlateConnection(id, node, supporting, supported, face, new ConnectionPlate(0.0095, 0.1, 0.23, Steel), bolts, weld),
        };
    }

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
            _ => [],
        };
    }

    /// <summary>Monta a ligação a partir dos campos; número inválido ou medida recusada lança <see cref="ArgumentException"/>.</summary>
    public static SteelConnection Build(string kind, int id, int node, int supporting, int supported, SupportFace face, IReadOnlyDictionary<string, string> v)
    {
        double Num(string key)
        {
            var text = v.TryGetValue(key, out var t) ? t.Trim().Replace(',', '.') : "";
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.IsFinite(x)
                ? x : throw new ArgumentException($"Valor inválido em {key}: \"{text}\".");
        }

        double M(string key) => Num(key) / 1000;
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
            _ => new ShearPlateConnection(id, node, supporting, supported, face, Plate("plate"), Bolts("bolts"), Weld("weld")),
        };
    }
}
