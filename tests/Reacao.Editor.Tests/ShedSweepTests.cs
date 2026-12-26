using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Varredura do gerador de galpão: vãos de 10 a 40 m, pés-direitos, inclinações, módulos e pressões de vento diferentes.
/// Em cada um, a troca pelo mais leve (com flecha e deslocamento do topo H/300) termina com todas as barras atendendo
/// e a taxa de aço numa faixa de sanidade.
/// </summary>
/// <remarks>
/// Cargas como em <see cref="GeneratedShedOptimizeTests"/>: telha 0,15 kN/m², sobrecarga 0,25 kN/m² (ABNT NBR 8800:2024,
/// B.5.1), fechamento 0,10 kN/m², vento com coeficientes redondos sobre a pressão q. Deslocamento do topo dos pilares
/// H/300 e flechas L/180 (terças) e L/250 (vigas de cobertura), ABNT NBR 8800:2024, Tabela B.1. A faixa da taxa só
/// pega um resultado absurdo; não é valor de referência.
/// </remarks>
public sealed class ShedSweepTests(ITestOutputHelper output)
{
    // Designação exata: "Ue 150 x 60 x 20 x 2,00" é a série da ABNT NBR 6355 (até 300 mm); "UE" em caixa alta são as de fabricante.
    internal static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    internal static ModelDocument Shed(double span, double bay, int bays, double eave, double slope, double q, int naves = 1, double mezzanineWidth = 0, double mezzanineHeight = 0,
        GeneratorEdits.ShedCrane? crane = null, SupportType baseSupport = SupportType.Pinned)
    {
        var ridge = eave + slope * span / 2;
        var rafter = Math.Sqrt(span * span / 4 + (ridge - eave) * (ridge - eave));
        var purlinSpaces = (int)Math.Ceiling(rafter / 2.2);
        var girtSpaces = (int)Math.Ceiling(eave / 2.2);
        var spacing = rafter / purlinSpaces;
        var gs = eave / girtSpaces;
        var length = bay * bays;
        var doc = GeneratorEdits.Shed(new Vec3(0, 0, 0), span, Enumerable.Repeat(bay, bays).ToList(), eave, ridge, purlinSpaces,
            S("W 310 x 38,7"), S("W 310 x 32,7"), S("Ue 150 x 60 x 20 x 2,00"), S("Redondo 12,70"), SteelGrades.A572Grade50.ToCoreMaterial(), baseSupport,
            sagRods: bay > 6.5 ? 2 : 1, sagRod: S("Redondo 12,70"), girtSpaces: girtSpaces, girt: S("Ue 150 x 60 x 20 x 2,00"), gableEnds: true,
            gablePost: S("W 200 x 15,0"), simplySupportedPurlins: true, naves: naves, steelSheeting: true,
            mezzanineWidth: mezzanineWidth, mezzanineHeight: mezzanineHeight, mezzanineBeam: S("W 310 x 32,7"), mezzanineColumn: S("W 200 x 15,0"), crane: crane).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(doc);
        // Longarina deitada (90° ou 270°); a terça só inclina com a água.
        bool Girt(Member x) => x.Design?.Role == MemberRole.Purlin && Math.Abs(Math.Sin(x.RollAngle)) > 0.5;
        bool Purlin(Member x) => x.Design?.Role == MemberRole.Purlin && !Girt(x);
        bool SideGirt(Member x, double xw) => Girt(x) && Math.Abs(x.Start.X - xw) < 1e-6 && Math.Abs(x.End.X - xw) < 1e-6;
        bool GableGirt(Member x, double yw) => Girt(x) && Math.Abs(x.Start.Y - yw) < 1e-6 && Math.Abs(x.End.Y - yw) < 1e-6;
        var members = m.Members.ToList();
        // Secundária do mezanino (ao longo de Y, na altura do piso): faixa de influência entre vizinhas, metade na borda.
        var floorSpacing = mezzanineWidth > 0 ? mezzanineWidth / Math.Ceiling(mezzanineWidth / 2.5 - 1e-9) : 0;
        double? Floor(Member x) => mezzanineWidth > 0 && x.Design?.Role == MemberRole.Beam && Math.Abs(x.Start.Z - mezzanineHeight) < 1e-6
            && Math.Abs(x.End.Z - mezzanineHeight) < 1e-6 && Math.Abs(x.Start.X - x.End.X) < 1e-6
            ? (x.Start.X < 1e-6 || Math.Abs(x.Start.X - mezzanineWidth) < 1e-6 ? floorSpacing / 2 : floorSpacing) : null;
        void Case(string name, LoadNature nature, Func<Member, (LoadDirection, double)?> f, bool sw = false)
        {
            var c = new LoadCase(name, sw) { Nature = nature };
            foreach (var x in members)
                if (f(x) is { } l)
                    c.Add(new MemberUniformLoad(x, l.Item1, l.Item2));
            m.AddLoadCase(c);
        }

        // Mezanino: laje de 3,0 kN/m² e sobrecarga de 5,0 kN/m², valores de teste.
        Case("G", LoadNature.Permanent, x => Purlin(x) ? (LoadDirection.GlobalZ, -0.15 * spacing) : Girt(x) ? (LoadDirection.GlobalZ, -0.10 * gs)
            : Floor(x) is { } b ? (LoadDirection.GlobalZ, -3.0 * b) : null, sw: true);
        Case("Q", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, -0.25 * spacing) : Floor(x) is { } b ? (LoadDirection.GlobalZ, -5.0 * b) : null);
        Case("V0", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, 1.0 * q * spacing)
            : SideGirt(x, 0) ? (LoadDirection.GlobalX, 0.7 * q * gs) : SideGirt(x, span * naves) ? (LoadDirection.GlobalX, 0.5 * q * gs) : null);
        Case("V90", LoadNature.Variable, x => Purlin(x) ? (LoadDirection.GlobalZ, 0.8 * q * spacing)
            : GableGirt(x, 0) ? (LoadDirection.GlobalY, 0.7 * q * gs) : GableGirt(x, length) ? (LoadDirection.GlobalY, 0.5 * q * gs)
            : SideGirt(x, 0) ? (LoadDirection.GlobalX, -0.7 * q * gs) : SideGirt(x, span * naves) ? (LoadDirection.GlobalX, 0.7 * q * gs) : null);
        var d = ModelBridge.FromModel(m);
        int K(int i) => d.LoadCases.First(c => c.Name == new[] { "G", "Q", "V0", "V90" }[i]).Key;
        d = PropertyEdits.AddCombination("ELU 01 — 1,25 G + 1,5 Q", [new(K(0), 1.25), new(K(1), 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 02 — 1,0 G + 1,4 V0", [new(K(0), 1.0), new(K(2), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 03 — 1,0 G + 1,4 V90", [new(K(0), 1.0), new(K(3), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 01 — G + Q", [new(K(0), 1.0), new(K(1), 1.0)]).Apply(d);
        // Frequente do vento (ψ1 = 0,3, NBR 8681) para o deslocamento do topo.
        d = PropertyEdits.AddCombination("ELS 02 — G + 0,3 V0", [new(K(0), 1.0), new(K(2), 0.3)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 03 — G + 0,3 V90", [new(K(0), 1.0), new(K(3), 0.3)]).Apply(d);
        return d;
    }

    [Theory]
    [InlineData(10, 5, 3, 4, 0.10, 0.40, 30)]
    [InlineData(15, 6, 4, 6, 0.10, 0.50, 30)]
    [InlineData(20, 6, 3, 5, 0.25, 0.35, 30)]
    [InlineData(25, 6, 5, 8, 0.10, 0.60, 40)]
    [InlineData(30, 7, 4, 8, 0.15, 0.70, 45)]
    // Pórtico de alma cheia de 40 m com base rotulada e vento forte: pesado (≈ 58 kg/m²); na prática vai treliça ou base engastada.
    [InlineData(40, 6, 5, 10, 0.10, 0.80, 65)]
    public void Galpao_otimizado_atende(double span, double bay, int bays, double eave, double slope, double q, double maxRate) =>
        Optimized(Shed(span, bay, bays, eave, slope, q), span * bay * bays, maxRate);

    [Fact]
    public void X_de_parede_e_cobertura_viram_pares_e_a_P_Delta_fecha_so_com_gravidade()
    {
        // Com a gravidade o pilar encurta e as duas diagonais do X ficam comprimidas; sem o par elas saíam da rigidez e a
        // P-Delta perdia a ELU 01 (mecanismo ao longo do galpão). Com o par cada uma fica com metade (ADR 00191).
        var doc = Shed(15, 6, 4, 6, 0.10, 0.50);
        var ties = doc.Members.Values.Count(m => m.AxialLimit == AxialLimit.TensionOnly && doc.BracingPairs.Any(p => p.Contains(m.Id)));
        Assert.Equal(2 * doc.BracingPairs.Count, ties);
        Assert.Equal(20, doc.BracingPairs.Count); // 2 módulos das pontas × (8 painéis da cobertura + 2 paredes)
        var set = AnalysisRunner.Run(doc, 0, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.Equal(doc.Combinations.Count, set.States.Count(s => s.Kind == ResultKind.Combination));
    }

    [Fact]
    public void Galpao_com_mezanino_otimizado_atende() => Optimized(Shed(20, 6, 4, 8, 0.10, 0.50, mezzanineWidth: 7.5, mezzanineHeight: 3.5), 20 * 24 + 7.5 * 24, 40);

    [Theory]
    [InlineData(25, 6, 5, 8, 0.10, 0.60, 42)]
    [InlineData(30, 7, 4, 8, 0.15, 0.70, 47)]
    public void Galpao_trocado_em_2a_ordem_atende_na_P_Delta(double span, double bay, int bays, double eave, double slope, double q, double maxRate) =>
        // Com os perfis iniciais a P-Delta perde combinações: os primeiros passos são em 1ª ordem e a troca termina na P-Delta.
        Optimized(Shed(span, bay, bays, eave, slope, q), span * bay * bays, maxRate, secondOrder: true);

    [Fact]
    public void Tres_naves_calculam_com_o_pilar_do_meio_dividido_nas_longarinas_do_oitao()
    {
        // Achado da frente de contraventamentos: sem a divisão, o nó da longarina ficava sobre o pilar (NO_SOBRE_BARRA) e
        // todas as combinações paravam em mecanismo.
        var doc = Shed(12, 6, 2, 6, 0.10, 0.50, naves: 3);
        var set = AnalysisRunner.Run(doc, 0, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, m => m.Text.Contains("NO_SOBRE_BARRA") || m.Severity == MessageSeverity.Error);
        Assert.Equal(doc.Combinations.Count, set.States.Count(s => s.Kind == ResultKind.Combination));
    }

    [Fact]
    public void Duas_naves_otimizadas_atendem() => Optimized(Shed(15, 6, 4, 6, 0.10, 0.50, naves: 2), 2 * 15 * 24, 30);

    [Fact]
    public void Duas_naves_altas_otimizadas_atendem_com_a_fila_do_meio_travada() =>
        // 2 × 20 m com 10 m de pé-direito: sem a escora da fila do meio o pilar central ficava com 10 m livres fora do plano.
        Optimized(Shed(20, 6, 4, 10, 0.10, 0.50, naves: 2), 2 * 20 * 24, 40);

    internal OptimizeResult Optimized(ModelDocument doc, double area, double maxRate, bool secondOrder = false)
    {
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: secondOrder ? 12 : 8, driftRatio: 300,
            cancellationToken: TestContext.Current.CancellationToken, secondOrder: secondOrder);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}, {g.Utilization:P0} {(g.Ok ? "" : "NÃO ATENDE")}");
        output.WriteLine($"análises {r.Analyses}, convergiu {r.Converged}, 2ª ordem {r.SecondOrder}, deslocamento {r.Drift:P0} do limite");
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Name));
        Assert.Equal(secondOrder, r.SecondOrder);

        var after = new DocumentHistory(doc);
        Assert.True(after.Execute(r.Edit));
        var forces = GroupOptimizer.Analyze(after.Current, secondOrder)!;
        var model = ModelBridge.ToModel(after.Current);
        var results = GroupOptimizer.Steel(model).Check(model, forces, after.Current.Members.Keys.ToList(), TestContext.Current.CancellationToken);
        var bad = results.Where(x => !(x.Status == CheckStatus.Ok || x.Notes.All(n => n.Id == "SEM_ESFORCOS"))).ToList();
        foreach (var x in bad.Take(8))
            output.WriteLine($"  {x.MemberId} {model.Members.First(mm => mm.Id == x.MemberId).Design?.Role} {after.Current.Members[x.MemberId].Section.Name}: {x.Status} {x.Utilization:P0} "
                + string.Join(" | ", x.Checks.Where(c => c.Utilization > 1).Select(c => $"{c.Id} {c.Utilization:P0}")) + " " + string.Join(" | ", x.Notes.Where(n => n.Id != "NBR14762_KL_NOMINAL").Select(n => n.Id)));
        var mass = Catalogs.Quantities.Quantities.Of(after.Current.Members.Values).Sum(l => l.Mass);
        output.WriteLine($"{mass:0} kg, {mass / area:0.0} kg/m², {bad.Count} barras não atendem");
        Assert.Empty(bad);
        Assert.InRange(mass / area, 8, maxRate);
        return r;
    }
}
