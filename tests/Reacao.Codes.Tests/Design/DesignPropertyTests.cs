using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;
using Xunit.Abstractions;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Sorteio da verificação completa (aço laminado e soldado, formado a frio, madeira), com esforços aleatórios de semente
/// fixa. Propriedades que valem por qualquer norma de estados-limite, sem conta à mão:
/// mais carga nunca melhora uma verificação; girar a barra 180° em torno do eixo (ou espelhá-la num plano de simetria da
/// seção, ou inverter as pontas) não muda o resultado; aço de f_y maior nunca piora uma verificação; e a barra que sai
/// "atende" tem verificação para cada esforço que recebeu, ou a nota que diz o que ficou de fora.
/// </summary>
public class DesignPropertyTests(ITestOutputHelper output)
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private const double L = 3;

    private static readonly ProfileShape[] SteelShapes =
    [
        ProfileShape.ParallelFlangeI, ProfileShape.TaperedFlangeI, ProfileShape.TaperedFlangeChannel, ProfileShape.Tee,
        ProfileShape.Angle, ProfileShape.FlatBar, ProfileShape.RoundBar, ProfileShape.CircularTube, ProfileShape.RectangularTube,
        ProfileShape.ColdFormedChannel, ProfileShape.ColdFormedLippedChannel, ProfileShape.ColdFormedAngle, ProfileShape.ColdFormedLippedZ,
        ProfileShape.ColdFormedHat,
    ];

    // Seções com os dois eixos de simetria: giro de 180° e espelho nos dois planos. T e U só no plano de simetria.
    private static bool DoublySymmetric(ProfileShape s) =>
        s is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI or ProfileShape.FlatBar or ProfileShape.RoundBar
            or ProfileShape.CircularTube or ProfileShape.RectangularTube;

    private static IEnumerable<CatalogProfile> Sample(ProfileShape shape, Random rnd, int count)
    {
        var list = ProfileCatalogs.All.SelectMany(c => c.Profiles.Where(p => p.Shape == shape)).ToList();
        return list.Count == 0 ? [] : Enumerable.Range(0, count).Select(_ => list[rnd.Next(list.Count)]);
    }

    private static Member Bar(CatalogProfile profile, SteelGrade grade, bool lying) =>
        new(1, new Node(1, 0, 0, 0), new Node(2, L, 0, 0), profile.ToCoreSection() with { AxisOnLocalY = lying ? SectionAxis.Y : SectionAxis.X }, grade.ToCoreMaterial())
        {
            Design = new MemberDesign { LateralBuckling = new() { Top = new() { UnbracedLength = L }, Bottom = new() { UnbracedLength = L } } },
        };

    private static MemberCheckResult Run(IMemberDesigner designer, Member bar, SectionForces[] stations)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, L, 0, 0);
        model.AddMember(new Member(1, a, b, bar.Section, bar.Material) { Design = bar.Design });
        return Assert.Single(designer.Check(model, new Forces(stations)));
    }

    // Esforços em proporção à seção, para cair perto do limite: N até 0,6·A·f_y, M até 0,5·W·f_y, V até 0,2·A·f_y/√3,
    // T até 0,05·W·f_y. Cada componente tem 50% de chance de ser nulo, para pegar os casos de um esforço só.
    private static SectionForces[] Random(Random rnd, double area, double wy, double wz, double fy)
    {
        double Pick(double max) => rnd.NextDouble() < 0.5 ? 0 : (2 * rnd.NextDouble() - 1) * max;
        var n = Pick(0.6 * area * fy);
        var vy = Pick(0.2 * area * fy / Math.Sqrt(3));
        var vz = Pick(0.2 * area * fy / Math.Sqrt(3));
        // Torção só em 1 de cada 5: formado a frio, I de mesas inclinadas e barra chata a recusam, e o resto ficaria sem sorteio.
        var t = rnd.NextDouble() < 0.8 ? 0 : (2 * rnd.NextDouble() - 1) * 0.05 * Math.Min(wy, wz) * fy;
        var my0 = Pick(0.5 * wy * fy);
        var my1 = Pick(0.5 * wy * fy);
        var mz0 = Pick(0.5 * wz * fy);
        var mz1 = Pick(0.5 * wz * fy);
        return [new(0, n, vy, vz, t, my0, mz0), new(L / 2, n, vy, vz, t, (my0 + my1) / 2, (mz0 + mz1) / 2), new(L, n, vy, vz, t, my1, mz1)];
    }

    private static SectionForces[] Scale(SectionForces[] s, double k) =>
        s.Select(f => new SectionForces(f.X, k * f.N, k * f.Vy, k * f.Vz, k * f.T, k * f.My, k * f.Mz)).ToArray();

    // Giro de 180° em torno de x: y → −y e z → −z.
    private static SectionForces[] Rotate(SectionForces[] s) =>
        s.Select(f => new SectionForces(f.X, f.N, -f.Vy, -f.Vz, f.T, -f.My, -f.Mz)).ToArray();

    // Espelho no plano xz (y → −y): V_y, M_z e T trocam de sinal.
    private static SectionForces[] MirrorY(SectionForces[] s) =>
        s.Select(f => new SectionForces(f.X, f.N, -f.Vy, f.Vz, -f.T, f.My, -f.Mz)).ToArray();

    // Espelho no plano xy (z → −z): V_z, M_y e T trocam de sinal.
    private static SectionForces[] MirrorZ(SectionForces[] s) =>
        s.Select(f => new SectionForces(f.X, f.N, f.Vy, -f.Vz, -f.T, -f.My, f.Mz)).ToArray();

    // Pontas trocadas (x → L − x): as cortantes trocam de sinal com dM/dx; momentos, normal e torção ficam.
    private static SectionForces[] Reverse(SectionForces[] s) =>
        s.Reverse().Select(f => new SectionForces(L - f.X, f.N, -f.Vy, -f.Vz, f.T, f.My, f.Mz)).ToArray();

    // Esbeltez recomendada com força axial desprezível vira nota (5.2.8.1, 5.3.7.1): conta como verificação com zero, para
    // que a recomendação que some com o aço mais forte (a força axial fica abaixo de 5% da resistente) não pareça omissão.
    private static Dictionary<string, double> Utilizations(MemberCheckResult r)
    {
        var u = r.Checks.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Max(c => c.Utilization));
        if (r.Notes.Any(n => n.Id == "ESBELTEZ_FORCA_AXIAL_DESPREZIVEL"))
            u.TryAdd("nbr8800.esbeltez", 0);
        return u;
    }

    private static string Describe(SectionForces[] s) => string.Join(" | ", s.Select(f => $"x={f.X:0.##} N={f.N:0.#} Vy={f.Vy:0.#} Vz={f.Vz:0.#} T={f.T:0.###} My={f.My:0.##} Mz={f.Mz:0.##}"));

    // Verificações que mudam: as que existem nos dois lados e pioram ou melhoram pela regra, e as que somem (uma verificação
    // nova do outro lado só conta se a regra disser: mais carga pode passar o limiar da torção de 1 N·m, por exemplo).
    private static string Diff(Dictionary<string, double> a, Dictionary<string, double> b, Func<double, double, bool> bad, bool newCounts = true) =>
        Diff(a, b, (_, x, y) => bad(x, y), newCounts);

    private static string Diff(Dictionary<string, double> a, Dictionary<string, double> b, Func<string, double, double, bool> bad, bool newCounts = true) =>
        string.Join(", ", a.Keys.Union(b.Keys).Order().Where(k => !b.ContainsKey(k) || (!a.ContainsKey(k) ? newCounts : bad(k, a[k], b[k])))
            .Select(k => $"{k}: {(a.TryGetValue(k, out var x) ? x.ToString("0.0000") : "—")} → {(b.TryGetValue(k, out var y) ? y.ToString("0.0000") : "—")}"));

    // Aço de f_y maior: a curva da FLT inelástica (5.4.2, Anexo G) é a reta entre M_pl e M_r até L_r, que cai com f_y; logo
    // depois do L_r do aço mais forte, a reta do mais fraco fica um pouco acima do M_cr elástico, igual para os dois. A
    // diferença é da própria norma e fica abaixo de 0,1%.
    private static bool WorseGrade(double a, double b) => b > a * (1 + 1e-3) + 1e-9;

    // Na flexão há outro salto da norma: com f_y maior, λ_p e λ_r (Anexo G) caem e a chapa pode passar de compacta ou
    // semicompacta a esbelta. O aço mais fraco fica com a reserva plástica (até M_pl = 1,5·W·f_y no eixo de menor
    // inércia), o mais forte só com W·f_y. Achado no U do sorteio (eixo de menor inércia, alma no limite λ_r: 13,2 contra
    // 14,3 kN·m). O teto é a razão das duas: 1,5·f_y1/f_y2.
    private static Func<string, double, double, bool> WorseSteel(double fy1, double fy2) => (id, a, b) =>
        id.Contains("flexao", StringComparison.Ordinal) || id.Contains("interacao", StringComparison.Ordinal)
            ? b > a * Math.Max(1, 1.5 * fy1 / fy2) * (1 + 1e-3) + 1e-9
            : WorseGrade(a, b);

    // Esforço que a barra recebeu e a família de verificações que o cobre; uma nota de pendência ou de omissão também vale.
    private static IEnumerable<string> Uncovered(MemberCheckResult r, SectionForces[] s)
    {
        if (r.Status != CheckStatus.Ok || r.Notes.Any(PendingChecks.IsPending))
            yield break;
        var ids = r.Checks.Select(c => c.Id).ToList();
        bool Has(params string[] parts) => ids.Any(id => parts.Any(p => id.Contains(p, StringComparison.Ordinal)));
        bool Noted(string prefix) => r.Notes.Any(n => n.Id.StartsWith(prefix, StringComparison.Ordinal));
        const double tiny = 1e-6;
        if (s.Any(f => f.N < -tiny) && !Has("compressao", "flexocompressao"))
            yield return "compressão";
        if (s.Any(f => f.N > tiny) && !Has("tracao", "flexotracao"))
            yield return "tração";
        if (s.Any(f => Math.Abs(f.Vy) > tiny || Math.Abs(f.Vz) > tiny) && !Has("cortante", "cisalhamento"))
            yield return "cortante";
        if (s.Any(f => Math.Abs(f.My) > tiny || Math.Abs(f.Mz) > tiny) && !Has("flexao", "interacao", "flexocompressao", "flexotracao"))
            yield return "flexão";
        // A fachada só verifica torção acima de 1 N·m (1e-3 kN·m): abaixo é resíduo da análise.
        if (s.Any(f => Math.Abs(f.T) > 1e-3) && !Has("torcao") && !Noted("TORCAO"))
            yield return "torção";
    }

    [Fact]
    public void Sorteio_da_verificacao_de_aco()
    {
        var rnd = new Random(20261226);
        var reasons = new List<string>();
        var designer = new SteelMemberDesigner();
        var problems = new List<string>();
        var (cases, skipped) = (0, 0);
        foreach (var shape in SteelShapes)
        {
            foreach (var profile in Sample(shape, rnd, 12))
            {
                var p = profile.Properties;
                // Um em cada três deitado (eixo y do perfil no y local), para passar pelo outro ramo da fachada.
                var lying = rnd.Next(3) == 0;
                var weak = Bar(profile, SteelGrades.A36, lying);
                var strong = Bar(profile, SteelGrades.A572Grade50, lying);
                for (var i = 0; i < 6; i++)
                {
                    cases++;
                    var f = Random(rnd, p.Area, p.Wx, p.Wy, 250e3);
                    var name = $"{shape} {profile.Designation}{(lying ? " deitado" : "")} [{Describe(f)}]";
                    var r = Run(designer, weak, f);
                    if (r.Status == CheckStatus.NotChecked)
                    {
                        skipped++;
                        reasons.Add($"{shape}: {string.Join(" ", r.Notes.Where(n => n.Kind == CriteriaIssueKind.Error).Select(n => n.Id))}");
                        continue;
                    }
                    var u = Utilizations(r);

                    var more = Utilizations(Run(designer, weak, Scale(f, 1.3)));
                    if (Diff(u, more, (a, b) => b < a - 1e-9, newCounts: false) is { Length: > 0 } d1)
                        problems.Add($"MAIS CARGA MELHORA {name}: {d1}");

                    var reversed = Utilizations(Run(designer, weak, Reverse(f)));
                    if (Diff(u, reversed, (a, b) => Math.Abs(a - b) > 1e-6 * Math.Max(1, a)) is { Length: > 0 } d2)
                        problems.Add($"PONTAS TROCADAS {name}: {d2}");

                    if (DoublySymmetric(shape))
                    {
                        foreach (var (label, g) in new[] { ("GIRO", Rotate(f)), ("ESPELHO Y", MirrorY(f)), ("ESPELHO Z", MirrorZ(f)) })
                        {
                            if (Diff(u, Utilizations(Run(designer, weak, g)), (a, b) => Math.Abs(a - b) > 1e-6 * Math.Max(1, a)) is { Length: > 0 } d3)
                                problems.Add($"{label} {name}: {d3}");
                        }
                    }

                    var stronger = Run(designer, strong, f);
                    if (stronger.Status != CheckStatus.NotChecked
                        && Diff(u, Utilizations(stronger), WorseSteel(250e3, 345e3), newCounts: false) is { Length: > 0 } d4)
                        problems.Add($"AÇO MAIS FORTE PIORA {name}: {d4}");

                    if (string.Join(", ", Uncovered(r, f)) is { Length: > 0 } d5)
                        problems.Add($"ATENDE SEM VERIFICAR {name}: {d5}; verificações {string.Join(" ", u.Keys)}; notas {string.Join(" ", r.Notes.Select(n => n.Id))}");
                }
            }
        }

        foreach (var line in problems)
            output.WriteLine(line);
        foreach (var g in reasons.GroupBy(x => x).OrderByDescending(g => g.Count()))
            output.WriteLine($"não verificado {g.Count()}× {g.Key}");
        output.WriteLine($"{cases} casos ({skipped} não verificados), {problems.Count} problemas");
        Assert.Empty(problems);
    }

    [Fact]
    public void Sorteio_da_verificacao_de_madeira()
    {
        var rnd = new Random(20261227);
        var designer = new TimberMemberDesigner();
        var problems = new List<string>();
        var classes = new[] { TimberClasses.D20, TimberClasses.D30, TimberClasses.D40, TimberClasses.D50, TimberClasses.D60 };
        var (cases, skipped) = (0, 0);
        for (var i = 0; i < 200; i++)
        {
            cases++;
            var (b, h) = (0.05 + 0.05 * rnd.Next(1, 4), 0.10 + 0.05 * rnd.Next(1, 7));
            var k = rnd.Next(classes.Length - 1);
            var section = new Section($"{b}x{h}", b * h, b * h * h * h / 12, h * b * b * b / 12, 0.0);
            Member Of(TimberClass c) => new(1, new Node(1, 0, 0, 0), new Node(2, L, 0, 0), section, c.ToCoreMaterial(c.E0Mean / 16)) { Design = new MemberDesign() };
            var f = Random(rnd, b * h, b * h * h / 6, h * b * b / 6, 0.4 * classes[k].Fc0k);
            var name = $"{classes[k].Name} {b}x{h} [{Describe(f)}]";
            var r = Run(designer, Of(classes[k]), f);
            if (r.Status == CheckStatus.NotChecked)
            {
                skipped++;
                continue;
            }
            var u = Utilizations(r);
            if (Diff(u, Utilizations(Run(designer, Of(classes[k]), Scale(f, 1.3))), (x, y) => y < x - 1e-9, newCounts: false) is { Length: > 0 } d1)
                problems.Add($"MAIS CARGA MELHORA {name}: {d1}");
            foreach (var (label, g) in new[] { ("GIRO", Rotate(f)), ("ESPELHO Y", MirrorY(f)), ("ESPELHO Z", MirrorZ(f)), ("PONTAS TROCADAS", Reverse(f)) })
            {
                if (Diff(u, Utilizations(Run(designer, Of(classes[k]), g)), (x, y) => Math.Abs(x - y) > 1e-6 * Math.Max(1, x)) is { Length: > 0 } d2)
                    problems.Add($"{label} {name}: {d2}");
            }

            // Classe mais forte: a dispensa da estabilidade lateral (NBR 7190-1, 6.5.6) depende de E_0/f_c0, que cai nas
            // classes altas, então a verificação pode aparecer; ela não pode passar do pior aproveitamento de antes.
            var next = Utilizations(Run(designer, Of(classes[k + 1]), f));
            if (Diff(u, next, WorseGrade, newCounts: false) is { Length: > 0 } d3)
                problems.Add($"CLASSE MAIS FORTE PIORA {name}: {d3}");
            else if (next.Values.DefaultIfEmpty().Max() > u.Values.DefaultIfEmpty().Max() * (1 + 1e-3) + 1e-9)
                problems.Add($"CLASSE MAIS FORTE PIORA O PIOR {name}: {Diff(u, next, WorseGrade)}");
            if (string.Join(", ", Uncovered(r, f)) is { Length: > 0 } d4)
                problems.Add($"ATENDE SEM VERIFICAR {name}: {d4}; verificações {string.Join(" ", u.Keys)}; notas {string.Join(" ", r.Notes.Select(n => n.Id))}");
        }

        foreach (var line in problems)
            output.WriteLine(line);
        output.WriteLine($"{cases} casos ({skipped} não verificados), {problems.Count} problemas");
        Assert.Empty(problems);
    }
}
