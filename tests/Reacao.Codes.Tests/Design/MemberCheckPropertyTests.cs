using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Timber;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Propriedades que toda verificação de barra precisa ter, conferidas em barras sorteadas de aço (todas as famílias do
/// catálogo), concreto e madeira: mais carga não melhora, seção menor não faz passar, inverter o sentido não muda nada e
/// várias combinações dão o pior de cada uma. São consequências físicas, sem tabela de referência; o número que abre cada
/// linha do erro é a semente que repete a barra.
/// </summary>
public class MemberCheckPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 100;

    private static readonly IReadOnlyList<IReadOnlyList<CatalogProfile>> Steel =
        ProfileLibrary.Embedded.Groups.Where(g => g.Fabrication is Fabrication.Rolled or Fabrication.Welded or Fabrication.ColdFormed)
            .SelectMany(g => g.Shapes).SelectMany(s => s.Series).Select(x => x.Family.Profiles).Where(p => p.Count > 0).ToList();

    private static readonly IReadOnlyList<IReadOnlyList<CatalogProfile>> Concrete =
    [
        [.. from b in new[] { 140, 200, 300, 400 } from h in new[] { 200, 300, 400, 600, 900 } select Create(ProfileShape.ConcreteRectangle, ("b", b), ("h", h))],
        [.. from d in new[] { 200, 300, 400, 600 } select Create(ProfileShape.ConcreteCircle, ("d", d))],
        [.. from bw in new[] { 120, 200 } from h in new[] { 400, 600 } from bf in new[] { 500, 800 } from hf in new[] { 80, 120 }
            select Create(ProfileShape.ConcreteTee, ("bw", bw), ("h", h), ("bf", bf), ("hf", hf))],
    ];

    private static readonly IReadOnlyList<IReadOnlyList<CatalogProfile>> Timber =
    [
        [.. from b in new[] { 50, 60, 100, 150 } from h in new[] { 100, 150, 200, 300 } select Create(ProfileShape.TimberRectangle, ("b", b), ("h", h))],
        [.. from d in new[] { 100, 150, 200, 300 } select Create(ProfileShape.TimberCircle, ("d", d))],
    ];

    private static CatalogProfile Create(ProfileShape shape, params (string Name, double Value)[] dimensions) =>
        ConcreteSections.Create(shape, dimensions.ToDictionary(d => d.Name, d => d.Value));

    /// <summary>Normal e torção constantes e momentos parabólicos nos dois planos; as cortantes são as derivadas deles.</summary>
    private sealed record Load(double N, double T, (double A, double B, double Q) Y, (double A, double B, double Q) Z)
    {
        public Load Times(double k) => new(k * N, k * T, (k * Y.A, k * Y.B, k * Y.Q), (k * Z.A, k * Z.B, k * Z.Q));

        public SectionForces At(double x, double length)
        {
            (double M, double V) Bending((double A, double B, double Q) m) =>
                (Math.Round(m.A + (m.B - m.A) * x / length + m.Q * x * (length - x) / 2, 10), (m.B - m.A) / length + m.Q * (length / 2 - x));
            var (y, z) = (Bending(Y), Bending(Z));
            return new(x, N, z.V, y.V, T, y.M, z.M);
        }
    }

    private sealed record Bar(IReadOnlyList<CatalogProfile> Family, CatalogProfile Profile, Material Material, IMemberDesigner Designer, SectionAxis Axis, double Length,
        Load[] Loads, MemberDesign Design) : IDesignForces
    {
        public static Bar Random(string kind, int seed)
        {
            var r = new Random(seed);
            double Around(double x) => r.NextDouble() < 0.25 ? 0 : x * (r.NextDouble() * 2 - 1);
            var families = kind switch { "aço" => Steel, "concreto" => Concrete, _ => Timber };
            var family = families[r.Next(families.Count)];
            var p = family[r.Next(family.Count)];
            var q = p.Properties;
            var axis = kind == "aço" && r.Next(4) == 0 ? SectionAxis.Y : SectionAxis.X;
            var (w1, w2) = axis == SectionAxis.Y ? (q.Wy, q.Wx) : (q.Wx, q.Wy);
            var length = Math.Round(Math.Clamp(Math.Sqrt(q.Ix / q.Area) * (10 + 150 * r.NextDouble()), 0.3, 15), 2);
            var role = kind == "concreto" ? p.Shape == ProfileShape.ConcreteTee || r.Next(2) == 0 && p.Shape != ProfileShape.ConcreteCircle ? MemberRole.Beam : MemberRole.Column
                : (MemberRole)r.Next(0, 5);
            // Pilar de λ acima de 90 leva dezenas de segundos (método geral com fluência, 15.8.4): fica fora do sorteio.
            if (role == MemberRole.Column && kind == "concreto")
                length = Math.Round((15 + 45 * r.NextDouble()) * Math.Sqrt(Math.Min(q.Ix, q.Iy) / q.Area), 2);
            // Inverter a barra espelha a seção no plano da alma: fora dos perfis simétricos em relação a ele, o momento lateral fica
            // nulo; também na viga de concreto, em que a flexão oblíqua é recusada.
            var lateral = kind == "concreto" ? role == MemberRole.Column : kind == "madeira" || p.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI
                or ProfileShape.MonosymmetricI or ProfileShape.CircularTube or ProfileShape.RectangularTube or ProfileShape.RoundBar or ProfileShape.FlatBar;
            var stress = kind switch { "aço" => 1.2e5, "concreto" => role == MemberRole.Column ? 1.0e4 : 1.5e4, _ => 0.5e4 };
            (double, double, double) Moments(double m) => (Around(m), Around(m), r.Next(2) * Around(8 * m / length / length));
            var axial = kind == "concreto" && role == MemberRole.Beam ? r.Next(2) * 0.1 : 1;
            Load Next() => new(Around(axial * q.Area * stress), r.Next(4) == 0 && q.J > 0 ? Around(q.J / Math.Sqrt(q.Area) * stress) : 0,
                Moments(w1 * stress), lateral ? Moments(w2 * 0.7 * stress) : default);
            var top = r.Next(3);
            return new(family, p, kind switch
                {
                    "aço" => (r.Next(2) == 0 ? SteelGrades.A572Grade50 : SteelGrades.A36).ToCoreMaterial(),
                    "concreto" => Catalogs.Materials.Concrete.FromFck(r.Next(4) switch { 0 => 20, 1 => 30, 2 => 50, _ => 70 }).ToCoreMaterial(),
                    _ => TimberClasses.D30.ToCoreMaterial(TimberClasses.D30.E0Mean / 16),
                },
                kind switch { "aço" => new SteelMemberDesigner(), "concreto" => new ConcreteMemberDesigner(), _ => new TimberMemberDesigner() },
                axis, length, [Next(), Next(), Next()], new MemberDesign
                {
                    Role = role,
                    BucklingY = r.Next(3) == 0 ? BucklingAxis.WithFactor(0.5 + r.NextDouble()) : null,
                    BucklingZ = r.Next(3) == 0 ? BucklingAxis.WithFactor(0.5 + r.NextDouble()) : null,
                    LateralBuckling = top == 0 ? null : new()
                    {
                        Top = top == 1 ? new() { UnbracedLength = length / 2 } : new() { BracePositions = [length * 0.3, length * 0.6] },
                        Bottom = r.Next(2) == 0 ? null : new() { BracePositions = [length * 0.4] },
                    },
                });
        }

        public Bar Scaled(double k) => this with { Loads = Loads.Select(l => l.Times(k)).ToArray() };

        /// <summary>A mesma barra do nó final para o inicial: x e y locais trocam de sinal, z local continua.</summary>
        public Bar Reversed() => this with
        {
            Loads = Loads.Select(l => l with { Y = (l.Y.B, l.Y.A, l.Y.Q), Z = (-l.Z.B, -l.Z.A, -l.Z.Q) }).ToArray(),
            Design = Design with
            {
                LateralBuckling = Design.LateralBuckling is not { } lb ? null : lb with { Top = Back(lb.Top), Bottom = Back(lb.Bottom) },
            },
        };

        private FlangeBracing? Back(FlangeBracing? f) => f?.BracePositions is { } p ? f with { BracePositions = p.Select(x => Length - x).Order().ToList() } : f;

        /// <summary>As combinações últimas "0", "1"... e as de serviço, frações da primeira.</summary>
        public IReadOnlyList<DesignCombination> Combinations =>
            [.. Loads.Select((_, i) => new DesignCombination($"{i}", true)), new("quase permanente", false), new("frequente", false)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            Enumerable.Range(0, 21).Select(i => ForcesAt(memberId, combination, i * Length / 20)!).ToList();

        public SectionForces? ForcesAt(int memberId, string combination, double x) =>
            (int.TryParse(combination, out var i) ? Loads[i] : Loads[0].Times(combination == "frequente" ? 0.5 : 0.4)).At(x, Length);

        public MemberCheckResult Check(CatalogProfile? other = null)
        {
            var model = new StructuralModel();
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), model.AddNode(2, Length, 0, 0), (other ?? Profile).ToCoreSection() with { AxisOnLocalY = Axis }, Material) { Design = Design });
            model.AddCombination(new LoadCombination("quase permanente", []) { Kind = CombinationKind.ServiceQuasiPermanent });
            model.AddCombination(new LoadCombination("frequente", []) { Kind = CombinationKind.ServiceFrequent });
            return Assert.Single(Designer.Check(model, this));
        }
    }

    private static void Each(string kind, Func<Bar, string?> property)
    {
        // O pilar de concreto dimensiona a armadura em cada verificação (cerca de 0,3 s): um quarto das barras.
        var count = kind == "concreto" ? Seeds / 4 : Seeds;
        var errors = Enumerable.Range(1, count).AsParallel().Select(seed =>
        {
            var bar = Bar.Random(kind, seed);
            string? e;
            try { e = property(bar); }
            catch (Exception x) when (x is not Xunit.Sdk.XunitException) { e = $"{x.GetType().Name}: {x.Message} {x.StackTrace?.Split('\n').FirstOrDefault()}"; }
            return e is null ? null : $"{seed} {bar.Profile.Designation} ({bar.Design.Role}, eixo {bar.Axis}, L = {bar.Length}): {e}";
        }).OfType<string>().ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} de {count} barras:\n{string.Join("\n", errors.Take(40))}");
    }

    private static bool Refused(MemberCheckResult r) => r.Status == CheckStatus.NotChecked;

    private static string Reasons(MemberCheckResult r) => string.Join(", ", r.Notes.Where(n => n.Kind == CriteriaIssueKind.Error).Select(n => n.Id));

    private static double Value(MemberCheckResult r, string id) => r.Checks.Where(c => c.Id == id).Select(c => c.Utilization).DefaultIfEmpty(0).Max();

    [Theory, InlineData("aço"), InlineData("concreto"), InlineData("madeira")]
    public void Aumentar_a_carga_nao_melhora_a_verificacao(string kind) => Each(kind, bar =>
    {
        var before = bar.Check();
        foreach (var k in new[] { 1.05, 2.0, 5.0 })
        {
            // Barra que deixa de ser verificada com mais carga (torção em formado a frio, que a NBR 14762 não cobre) é recusa, não melhora.
            var after = bar.Scaled(k).Check();
            // A fissuração fica de fora: ela usa a armadura do ELU, que cresce com a carga e reduz a tensão no aço.
            bool Fails(MemberCheckResult r) => r.Checks.Any(c => c.Id != "FISSURACAO" && !c.Ok);
            if (Refused(before) && !Refused(after) || Fails(before) && !Refused(after) && !Fails(after))
                return $"{before.Status} vira {after.Status} com a carga x {k} {Reasons(before)}";
            // No concreto o aproveitamento é com a armadura necessária, que sobe com a carga: vale só a situação da barra.
            if (kind != "concreto" && !Refused(after) && before.Checks.FirstOrDefault(c => Value(after, c.Id) < c.Utilization * (1 - 1e-6) - 1e-9) is { } c)
                return $"{c.Id} cai de {c.Utilization:0.0000} para {Value(after, c.Id):0.0000} com a carga x {k}";
            before = after;
        }

        return null;
    });

    [Theory, InlineData("aço"), InlineData("concreto"), InlineData("madeira")]
    public void Inverter_o_sentido_da_barra_nao_muda_a_verificacao(string kind) => Each(kind, bar =>
    {
        var (a, b) = (bar.Check(), bar.Reversed().Check());
        if (a.Status != b.Status)
            return $"{a.Status} vira {b.Status} {Reasons(a)} {Reasons(b)}";
        return a.Checks.Concat(b.Checks).Select(c => c.Id).Distinct().FirstOrDefault(id => Math.Abs(Value(a, id) - Value(b, id)) > 1e-6 * Math.Max(1, Value(a, id))) is { } id
            ? $"{id} {Value(a, id):0.0000} vira {Value(b, id):0.0000}" : null;
    });

    [Theory, InlineData("aço"), InlineData("concreto"), InlineData("madeira")]
    public void Varias_combinacoes_dao_a_pior_de_cada_uma(string kind) => Each(kind, bar =>
    {
        var all = bar.Check();
        foreach (var load in bar.Loads)
        {
            var one = (bar with { Loads = [load] }).Check();
            if (one.Notes.Any(n => n.Id == "SEM_ESFORCOS"))
                continue;
            if (Refused(one) ? !Refused(all) : one.Status == CheckStatus.Fails && all.Status == CheckStatus.Ok)
                return $"uma combinação sozinha dá {one.Status} e todas juntas {all.Status} {Reasons(one)}";
            if (Refused(all) || kind == "concreto" && bar.Design.Role == MemberRole.Column)
                continue;
            // Fissuração: a armadura vem das outras combinações. Esbeltez: tracionada (L/r ≤ 300) sozinha e comprimida (K·L/r ≤ 200) com as outras.
            if (one.Checks.FirstOrDefault(c => c.Id != "FISSURACAO" && !c.Id.Contains("esbeltez") && Value(all, c.Id) < c.Utilization * (1 - 1e-6) - 1e-9) is { } c)
                return $"{c.Id} {c.Utilization:0.0000} sozinha e {Value(all, c.Id):0.0000} com as outras";
        }

        return null;
    });

    [Theory, InlineData("aço"), InlineData("concreto"), InlineData("madeira")]
    public void O_aproveitamento_e_a_situacao_dizem_o_mesmo(string kind) => Each(kind, bar =>
        bar.Check().Checks.Where(c => c.Trail.Verdict is { } v && (v.Ok != c.Ok || double.IsNaN(c.Utilization) || c.Utilization < 0 || Math.Abs(v.Utilization - c.Utilization) > 1e-9 * Math.Max(1, c.Utilization)))
            .Select(c => $"{c.Id}: {c.Utilization:0.0000}, trilha {c.Trail.Verdict}").FirstOrDefault());

    /// <summary>
    /// Barra levada até passar um pouco do limite: o perfil da mesma família com todas as cotas menores ou iguais não pode atender.
    /// Exceções da geometria: a esbeltez (alma mais baixa aumenta o raio de giração no eixo menor) e o U fletido no eixo menor
    /// (alma mais baixa aproxima o centroide da borda livre e aumenta o módulo resistente).
    /// </summary>
    [Theory, InlineData("aço"), InlineData("concreto"), InlineData("madeira")]
    public void Reduzir_a_secao_nao_faz_a_barra_passar(string kind) => Each(kind, bar =>
    {
        static double Strength(MemberCheckResult r) => r.Checks.Where(c => !c.Id.Contains("esbeltez")).Select(c => c.Utilization).DefaultIfEmpty(0).Max();
        var u = Strength(bar.Check());
        if (u is <= 0 or double.PositiveInfinity
            || (bar.Axis == SectionAxis.Y && bar.Profile.Shape is ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel))
            return null;
        bar = bar.Scaled(Math.Max(1.03 / u, kind == "concreto" ? 1.3 : 0));
        var full = bar.Check();
        if (Refused(full) || Strength(full) <= 1)
            return null;
        foreach (var smaller in bar.Family.Where(p => p != bar.Profile && p.Dimensions.Count == bar.Profile.Dimensions.Count
            && p.Dimensions.All(d => bar.Profile.Dimensions.TryGetValue(d.Key, out var v) && d.Value <= v)).OrderByDescending(p => p.Properties.Area).Take(4))
        {
            var after = bar.Check(smaller);
            if (!Refused(after) && Strength(after) <= 1)
                return $"{full.Governing!.Id} {Strength(full):0.000}, e o {smaller.Designation} atende com {Strength(after):0.000}";
        }

        return null;
    });

    /// <summary>
    /// Formados a frio com carga nos dois planos: a NBR 14762 não passa do início de escoamento (9.6 a 9.9), então o aproveitamento
    /// nunca fica abaixo da tensão elástica da seção bruta, (|N|/A + |M_x|/W_x + |M_y|/W_y)·γ/f_y, em nenhuma seção.
    /// </summary>
    [Fact]
    public void Formado_a_frio_nao_fica_abaixo_da_tensao_elastica()
    {
        var families = ProfileLibrary.Embedded.Groups.Where(g => g.Fabrication == Fabrication.ColdFormed)
            .SelectMany(g => g.Shapes).SelectMany(s => s.Series).Select(x => x.Family.Profiles).Where(p => p.Count > 0).ToList();
        var bars = Enumerable.Range(1, Seeds).AsParallel().Select<int, (bool Checked, string? Error)>(seed =>
        {
            var r = new Random(seed);
            var bar = Bar.Random("aço", seed);
            var family = families[r.Next(families.Count)];
            var p = family[r.Next(family.Count)];
            var q = p.Properties;
            const double stress = 1.2e5;
            double Around(double x) => r.NextDouble() < 0.25 ? 0 : x * (r.NextDouble() * 2 - 1);
            var length = Math.Round(Math.Sqrt(q.Ix / q.Area) * (10 + 100 * r.NextDouble()), 2);
            (double, double, double) Moments(double w) => (Around(w * stress), Around(w * stress), r.Next(2) * Around(8 * w * stress / length / length));
            bar = bar with { Family = family, Profile = p, Axis = SectionAxis.X, Length = length, Loads = [new Load(Around(q.Area * stress), 0, Moments(q.Wx), Moments(q.Wy))], Design = new MemberDesign { Role = MemberRole.Beam } };
            var check = bar.Check();
            // Os tubos vão pela NBR 8800 (seção plástica).
            if (Refused(check) || !check.Checks.Any(c => c.Id.StartsWith("nbr14762", StringComparison.Ordinal)))
                return (false, null);
            var fy = SteelGrades.Of(bar.Material)!.Fy;
            var worst = bar.Stations(1, "0").Max(f => Math.Abs(f.N) / q.Area + Math.Abs(f.My) / q.Wx + Math.Abs(f.Mz) / q.Wy) * 1.10 / fy;
            return (true, check.Utilization < worst * (1 - 1e-6) ? $"{seed} {p.Designation}: {check.Governing!.Id} {check.Utilization:0.000} contra {worst:0.000} elástico" : null);
        }).ToList();
        Assert.True(bars.Count(b => b.Checked) > bars.Count / 5, $"só {bars.Count(b => b.Checked)} de {bars.Count} verificadas");
        var errors = bars.Select(b => b.Error).OfType<string>().ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} de {bars.Count}:\n{string.Join("\n", errors.Take(40))}");
    }
}
