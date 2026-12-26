using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Propriedades das ligações com casos sorteados: mais esforço não melhora, chapa mais fina ou aço mais fraco não melhora e
/// o veredito da ligação não esconde um passo que falha. São consequências físicas, sem tabela de referência; o número que
/// abre cada linha do erro é a semente que repete o caso.
/// </summary>
public class ConnectionPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 400;

    /// <summary>Ligação sorteada: a trilha para os esforços vezes "load" e a espessura das chapas vezes "plate".</summary>
    private delegate CalcStep Check(double load, double plate);

    private static readonly double[] Bolts = [0.0127, 0.016, 0.019, 0.022, 0.0254];
    private static readonly double[] Plates = [0.0063, 0.008, 0.0095, 0.0125, 0.016, 0.019, 0.025];

    private static double Pick(Random r, double[] from) => from[r.Next(from.Length)];

    private static double Between(Random r, double a, double b) => a + (b - a) * r.NextDouble();

    private static BoltGroup Group(Random r, int columns)
    {
        var d = Pick(r, Bolts);
        return new(d, r.Next(2) == 0 ? "ASTM F3125 A325" : "ISO 4016 classe 8.8", r.Next(2, 6), columns, Between(r, 2.7, 4) * d, columns > 1 ? Between(r, 2.7, 4) * d : 0,
            Between(r, 1.4, 2.5) * d, Between(r, 1.4, 2.5) * d);
    }

    private static Check Random(string kind, Random r)
    {
        switch (kind)
        {
            case "chapa de cisalhamento":
            {
                var b = Group(r, r.Next(1, 3));
                var (t, v, n) = (Pick(r, Plates), Between(r, 5, 300), r.Next(2) * Between(r, 0, 60));
                var (width, height) = (b.EndDistance + (b.Columns - 1) * b.Gauge + b.EndDistance + 0.012, 2 * b.EdgeDistance + (b.Rows - 1) * b.Pitch);
                return (k, p) => ShearPlateDesign.Check(new ShearPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(p * t, width, height, "MR250"), b,
                    new FilletWeld(0.006, height, 485e3)), 0.0075, "MR250", k * v, 0.4, 0.0125, "AR350", k * n);
            }

            case "chapa de topo":
            {
                var b = Group(r, 2) with { Gauge = 0.1 };
                var (t, v) = (Pick(r, Plates), Between(r, 5, 400));
                var height = 2 * b.EdgeDistance + (b.Rows - 1) * b.Pitch;
                var weld = new FilletWeld(0.005, height, 485e3);
                return (k, p) => EndPlateDesign.Check(new EndPlateConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionPlate(p * t, 0.1 + 2 * b.EndDistance, height, "MR250"), b, weld, weld),
                    0.0075, "MR250", 0.0125, "AR350", k * v);
            }

            case "cantoneiras":
            {
                var b = Group(r, 1);
                var (t, v) = (Pick(r, [0.0063, 0.008, 0.0095]), Between(r, 5, 400));
                return (k, p) => DoubleAngleDesign.Check(new DoubleAngleConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new AngleCleat(0.102, 0.102, p * t, 2 * b.EdgeDistance + (b.Rows - 1) * b.Pitch, "MR250"), b, b),
                    0.0075, "MR250", 0.0125, "AR350", k * v);
            }

            case "emenda":
            {
                var model = new StructuralModel();
                var steel = SteelGrades.MR250.ToCoreMaterial();
                var section = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
                var n1 = model.AddNode(1, 3, 0, 3);
                model.AddMember(new Member(1, model.AddNode(2, 0, 0, 3), n1, section, steel));
                model.AddMember(new Member(2, n1, model.AddNode(3, 6, 0, 3), section, steel));
                var (tf, tw, n, v, m) = (Pick(r, Plates), Pick(r, Plates), r.Next(2) * Between(r, 0, 300), Between(r, 0, 150), Between(r, 0, 150));
                return (k, p) => SpliceDesign.Check(model, new SpliceConnection(1, 1, 1, 2,
                    new ConnectionPlate(p * tf, 0.40, 0.20, "MR250"), new BoltGroup(0.019, "ASTM F3125 A325", 2, 3, 0.110, 0.070, 0.045, 0.040),
                    new ConnectionPlate(p * tw, 0.20, 0.22, "MR250"), new BoltGroup(0.019, "ASTM F3125 A325", 3, 1, 0.070, 0, 0.040, 0.040)), k * n, k * v, k * m).Trail!;
            }

            case "base de pilar":
            {
                var (d, bf) = (Between(r, 0.15, 0.5), Between(r, 0.1, 0.3));
                var anchors = 2 * r.Next(2, 4);
                var (a1, db) = (Between(r, 0.04, 0.08), Pick(r, Bolts));
                var a2 = Between(r, 0.1, 0.25);
                var (t, n, m) = (Pick(r, Plates), Between(r, -150, 800), r.Next(3) == 0 ? 0 : Between(r, 0, 120));
                // Sem cortante: mais momento alarga a faixa comprimida (caso C3) e o atrito cresce, o que é da norma.
                var steel = new Reacao.Codes.Nbr.SteelGrade(250e3, 400e3, 200e6, 77e6);
                return (k, p) => Nbr8800ColumnBase.Check(new ColumnBase(d, bf, 0.0063, 1, anchors, db, a1, a2, d / 2 + a1, p * t, steel, steel, 25e3, 1.5), k * n, k * m).Trail;
            }

            case "nó de tubo circular":
            {
                var d0 = Between(r, 0.1, 0.3);
                var t0 = d0 / Between(r, 12, 45);
                var (d1, a1, a2, n) = (d0 * Between(r, 0.35, 0.7), Between(r, 0.7, 1.1), Between(r, 0.7, 1.1), Between(r, 5, 200));
                var chord = r.Next(2) * Between(r, 0, 300);
                var braces = r.Next(1, 3);
                return (k, p) => TubeJointDesign.Check(d0, p * t0, Math.PI * d0 * t0, "AR350", k * chord,
                    [.. new[] { new TubeBrace(2, d1, 0.004, a1, k * n, 0, 0.005), new TubeBrace(3, d1, 0.004, a2, 0, k * n, 0.005) }.Take(braces)], "AR350");
            }

            case "nó de tubo retangular":
            {
                var b0 = Between(r, 0.1, 0.25);
                var (h0, t0) = (b0 * Between(r, 1, 1.5), b0 / Between(r, 12, 30));
                var b1 = b0 * Between(r, 0.35, 0.7);
                var (a1, a2, n, chord) = (Between(r, 0.7, 1.1), Between(r, 0.7, 1.1), Between(r, 5, 200), r.Next(2) * Between(r, 0, 300));
                var braces = r.Next(1, 3);
                return (k, p) => RhsJointDesign.Check(h0, b0, p * t0, 2 * (h0 + b0) * t0, "AR350", k * chord,
                    [.. new[] { new RhsBrace(2, b1, b1, 0.004, false, a1, 0, k * n, 0, 0.005), new RhsBrace(3, b1, b1, 0.004, false, a2, 0, 0, k * n, 0.005) }.Take(braces)], "AR350");
            }

            case "base de tubo":
            {
                var round = r.Next(2) == 0;
                var (w, t) = (Between(r, 0.1, 0.3), Between(r, 0.004, 0.01));
                var s = new BraceSection(round ? BraceShape.CircularTube : BraceShape.RectangularTube, (round ? Math.PI * w : 4 * w) * t, w, t, 0, w);
                var (plate, compression, tension, shear) = (Pick(r, Plates), Between(r, 0, 600), r.Next(2) * Between(r, 0, 150), Between(r, 0, 60));
                var (anchor, edge) = (Pick(r, Bolts), Between(r, 0.035, 0.06));
                return (k, p) => TubeBaseDesign.Check(s, new TubeBaseLayout(w + 2 * edge + 0.1, w + 2 * edge + 0.1, p * plate, anchor, edge, 0.005, 25e3), k * compression, k * tension, k * shear);
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    public static TheoryData<string> Kinds => ["chapa de cisalhamento", "chapa de topo", "cantoneiras", "emenda", "base de pilar", "nó de tubo circular", "nó de tubo retangular", "base de tubo"];

    /// <summary>
    /// Passos que pioram com a chapa mais grossa, por regra: a garganta da solda proporcional à chapa e a punção da alma do apoio.
    /// </summary>
    private static IEnumerable<TrailVerdict> Verdicts(CalcStep root) =>
        root.All().Where(s => s != root && !s.Id.EndsWith(".garganta", StringComparison.Ordinal) && s.Id != "ligacao.chapa-cisalhamento.puncao"
            || s == root && root.Id == "nbr8800.base").Select(s => s.Verdict).OfType<TrailVerdict>();

    private static double Worst(CalcStep root) => Verdicts(root).Select(v => v.Utilization).DefaultIfEmpty(0).Max();

    private static bool Ok(CalcStep root) => Verdicts(root).All(v => v.Ok);

    private static void Each(string kind, Func<Check, string?> property)
    {
        var errors = Enumerable.Range(1, Seeds).Select(seed =>
        {
            var check = Random(kind, new Random(seed));
            return property(check) is { } e ? $"{seed}: {e}" : null;
        }).OfType<string>().ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} de {Seeds} casos:\n{string.Join("\n", errors.Take(8))}");
    }

    /// <summary>Nulo quando a norma manda mudar a ligação em vez de dar um aproveitamento (base de pilar, 6.7.2.2-c).</summary>
    private static CalcStep? Try(Check c, double load, double plate)
    {
        try { return c(load, plate); }
        catch (ArgumentException) { return null; }
    }

    private static string? NotBetter(CalcStep? before, CalcStep? after)
    {
        if (before is null || after is null)
            return before is null && after is not null && Ok(after) ? "era recusada e passa a atender" : null;
        if (!Ok(before) && Ok(after))
            return $"não atendia ({Worst(before):0.000}) e passa a atender ({Worst(after):0.000})";
        return Worst(after) < Worst(before) * (1 - 1e-9) - 1e-9 ? $"cai de {Worst(before):0.0000} para {Worst(after):0.0000}" : null;
    }

    [Theory, MemberData(nameof(Kinds))]
    public void Aumentar_os_esforcos_nao_melhora(string kind) => Each(kind, c => NotBetter(Try(c, 1, 1), Try(c, 1.1, 1)) ?? NotBetter(Try(c, 1.1, 1), Try(c, 3, 1)));

    [Theory, MemberData(nameof(Kinds))]
    public void Afinar_a_chapa_nao_melhora(string kind) => Each(kind, c => NotBetter(Try(c, 1, 1), Try(c, 1, 0.8)));

    [Theory, MemberData(nameof(Kinds))]
    public void O_veredito_nao_esconde_um_passo_que_falha(string kind) => Each(kind, c =>
        new[] { 1.0, 3.0 }.Select(k => Try(c, k, 1)).OfType<CalcStep>().Select(root =>
            root.Verdict is { Ok: true } && root.All().FirstOrDefault(s => s.Verdict is { Ok: false }) is { } hidden ? $"atende, mas \"{hidden.Title}\" falha ({hidden.Verdict!.Utilization:0.000})"
            : root.All().FirstOrDefault(s => s.Verdict is { } v && (v.Ok ? !(v.Utilization <= 1 + 1e-9) : !(v.Utilization >= 1 - 1e-9))) is { } odd ? $"\"{odd.Title}\": {(odd.Verdict!.Ok ? "atende" : "não atende")} com {odd.Verdict.Utilization:0.000}"
            : null).FirstOrDefault(e => e is not null));
}
