using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Prédio de aço de 5 pavimentos com laje mista saído do gerador, com cargas e combinações: base para a troca pelo mais
/// leve e para o fluxo até o memorial (frente de testes).
/// </summary>
/// <remarks>
/// Malha 3 × 8 m por 2 × 9 m, pavimentos de 3,5 m, duas secundárias por vão, X nos vãos do meio, MF-75 com 75 mm de
/// capa (f_ck 25 MPa). Cargas de teste, não de projeto: permanente 3,5 kN/m² (laje e revestimento) mais o peso próprio,
/// uso 3,0 kN/m², vento q = 0,6 kN/m² com coeficiente total 1,2 nos pilares da fachada de barlavento. Combinações da
/// ABNT NBR 8681 com γ_g = 1,4, γ_q = 1,5, ψ0 = 0,6 do vento como secundária; serviço com G + Q e G + 0,3 V.
/// Deslocamento entre pavimentos h/500 (ABNT NBR 8800:2024, Tabela B.1). O mesmo prédio montado à mão está em
/// /mnt/project-files/testes-desempenho/predio-aco-5-pavimentos-laje-mista.reacao (frente de testes).
/// </remarks>
public sealed class SteelBuildingTests(ITestOutputHelper output)
{
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    /// <summary>
    /// X de barra redonda: nas fachadas em Y ela fura a alma do pilar, e o pé sobe 5 cm para a porca não bater na placa de base;
    /// nas em X ela vai soldada na cartela da mesa, no nível da base. Com perfil aberto nada é partido.
    /// </summary>
    [Theory]
    [InlineData("Redondo 25,40", 4)]
    [InlineData("W 200 x 26,6", 0)]
    public void Pe_do_X_de_barra_redonda_acima_da_placa_de_base(string brace, int split)
    {
        var d = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), [6, 6, 6], [8], [3.5, 3.5], S("HP 310 x 110,0"), S("W 460 x 60,0"), S("W 360 x 51,0"),
            S(brace), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned).Apply(ModelDocument.Empty());
        var stubs = d.Members.Values.Where(m => m.Criterion?.Name == "Prédio · pilares" && Math.Abs(m.End.Z - 0.05) < 1e-9).ToList();
        Assert.Equal(split, stubs.Count);
        Assert.Equal(split, d.Pieces.Count(p => stubs.Any(s => p.Members.Contains(s.Id))));
        var braces = d.Members.Values.Where(m => m.Design?.Role == MemberRole.Brace && Math.Min(m.Start.Z, m.End.Z) < 0.1).ToList();
        Assert.NotEmpty(braces);
        Assert.All(braces, m => Assert.Equal(split > 0 && Math.Abs(m.Start.X - m.End.X) < 1e-9 ? 0.05 : 0, Math.Min(m.Start.Z, m.End.Z), 9));
    }

    public static readonly double[] SpansX = [8, 8, 8], SpansY = [9, 9], Heights = [3.5, 3.5, 3.5, 3.5, 3.5];

    /// <summary>O prédio com cargas e combinações, pronto para calcular (reaproveitado pela frente de testes).</summary>
    public static ModelDocument Building()
    {
        var doc = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), SpansX, SpansY, Heights, S("HP 310 x 110,0"), S("W 460 x 60,0"), S("W 360 x 51,0"),
            S("W 200 x 26,6"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned, secondaries: 2,
            deck: new DeckSlab(FormHeight: 0.075, TopThickness: 0.075, Fck: 25)).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(doc);
        var (lx, ly, q) = (SpansX.Sum(), SpansY.Sum(), 0.6);
        double Trib(double v, double[] spans)
        {
            var edges = new List<double> { 0 };
            foreach (var s in spans) edges.Add(edges[^1] + s);
            var i = edges.FindIndex(e => Math.Abs(e - v) < 1e-6);
            return ((i > 0 ? spans[i - 1] : 0) + (i < spans.Length ? spans[i] : 0)) / 2;
        }

        bool Column(Member x) => x.Design?.Role == MemberRole.Column || x.Criterion?.Name == "Prédio · pilares";
        var columns = m.Members.Where(Column).ToList();
        void Case(string name, LoadNature nature, bool sw, Func<Member, (LoadDirection, double)?> f)
        {
            var c = new LoadCase(name, sw) { Nature = nature };
            foreach (var x in columns)
                if (f(x) is { } l)
                    c.Add(new MemberUniformLoad(x, l.Item1, l.Item2));
            m.AddLoadCase(c);
        }

        Case("G", LoadNature.Permanent, true, _ => null);
        Case("Q", LoadNature.Variable, false, _ => null);
        Case("VX", LoadNature.Variable, false, x => Math.Abs(x.Start.X) < 1e-6 ? (LoadDirection.GlobalX, 1.2 * q * Trib(x.Start.Y, SpansY)) : null);
        Case("VY", LoadNature.Variable, false, x => Math.Abs(x.Start.Y) < 1e-6 ? (LoadDirection.GlobalY, 1.2 * q * Trib(x.Start.X, SpansX)) : null);
        var d = ModelBridge.FromModel(m);
        int K(int i) => d.LoadCases[i].Key;
        // Laje de steel deck lançada pelo gerador: o peso dela entra no peso próprio; na laje, 1,0 kN/m² de revestimento e 3,0 de uso.
        var slabs = d.Plates.Keys.ToList();
        d = PlateEdits.AddPlatePressure(slabs, K(0), -1.0).Apply(d);
        d = PlateEdits.AddPlatePressure(slabs, K(1), -3.0).Apply(d);
        d = PropertyEdits.AddCombination("ELU 01 — 1,4 G + 1,5 Q", [new(K(0), 1.4), new(K(1), 1.5)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 02 — 1,4 G + 1,5 Q + 0,84 VX", [new(K(0), 1.4), new(K(1), 1.5), new(K(2), 0.84)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 03 — 1,4 G + 1,5 Q + 0,84 VY", [new(K(0), 1.4), new(K(1), 1.5), new(K(3), 0.84)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 04 — 1,4 G + 1,05 Q + 1,4 VX", [new(K(0), 1.4), new(K(1), 1.05), new(K(2), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELU 05 — 1,4 G + 1,05 Q + 1,4 VY", [new(K(0), 1.4), new(K(1), 1.05), new(K(3), 1.4)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 01 — G + Q", [new(K(0), 1.0), new(K(1), 1.0)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 02 — G + 0,3 VX", [new(K(0), 1.0), new(K(2), 0.3)]).Apply(d);
        d = PropertyEdits.AddCombination("ELS 03 — G + 0,3 VY", [new(K(0), 1.0), new(K(3), 0.3)]).Apply(d);
        return d;
    }

    [Fact]
    public void Predio_gerado_tem_vigas_rotuladas_diafragmas_e_calcula()
    {
        var d = Building();
        string? C(Member m) => m.Criterion?.Name;
        // Por piso: 12 pilares, 3 eixos × 3 vãos × 3 partes de principal, 4 × 2 vigas em Y, 6 × 2 secundárias, 8 diagonais de
        // cantoneira ligadas no cruzamento (16 trechos, rotulados na ponta de fora e contínuos no nó do meio).
        Assert.Equal(5 * (12 + 27 + 8 + 12 + 16), d.Members.Count);
        var halves = d.Members.Values.Where(m => C(m) == "Prédio · contraventamento").ToList();
        Assert.Equal(5 * 16, halves.Count);
        Assert.All(halves, m => Assert.Equal(MemberBehavior.Frame, m.Behavior));
        Assert.All(halves, m => Assert.Equal(1, new[] { m.ConnectionAtStart, m.ConnectionAtEnd }.Count(e => e == EndConnection.Pinned)));
        Assert.Equal(5 * 12, d.Members.Values.Count(m => C(m) == "Prédio · pilares"));
        Assert.Equal(5 * 12, d.Members.Values.Count(m => C(m) == "Prédio · vigas secundárias"));
        Assert.Equal(5, d.Diaphragms.Count);
        Assert.All(d.Diaphragms, x => Assert.Equal(12 + 3 * 6, x.Nodes.Count)); // pilares e pontas das secundárias
        Assert.Equal(5 * (2 * 3 + 2 * 2), d.LoadPanels.Count); // fachadas
        // Laje de steel deck em cada vão de cada piso (no lugar dos panos de piso): nervuras ao longo de X, peso no peso próprio.
        Assert.Equal(5 * 6, d.Plates.Count);
        Assert.All(d.Plates.Values, p => Assert.Equal(SlabType.SteelDeck, p.System!.Type));
        Assert.All(d.Plates.Values, p => Assert.Equal(new Vector3(1, 0, 0), p.System!.Direction));
        Assert.Equal(5 * 9, d.Pieces.Count);

        // Secundária: torção solta no início, rotulada no fim; viga mista com fôrma perpendicular e conectores até o meio do vão.
        var s = d.Members.Values.First(m => C(m) == "Prédio · vigas secundárias");
        Assert.Equal((new EndConnection(Mx: 0, My: 0, Mz: 0), EndConnection.Pinned), (s.ConnectionAtStart, s.ConnectionAtEnd));
        var crit = d.DesignCriteria.Single(c => c.Name == "Prédio · vigas secundárias");
        Assert.Equal("2", crit.Options!["composite.slab.kind"]);
        Assert.Equal(350, crit.Design.Deflection!.Total!.Ratio);
        Assert.Equal("15", s.Criterion!.Options!["composite.stud.count"]); // 4,5 m / 0,3 m
        Assert.Equal("3", d.DesignCriteria.Single(c => c.Name == "Prédio · vigas principais").Options!["composite.slab.kind"]);
        // Armadura que cruza a viga (L.5.3.4 a L.5.3.6) e contraflecha do concreto fresco (Tabela B.1, δ_0) já no critério.
        Assert.Equal("1.38", crit.Options[CompositeBeamKeys.TransverseSteel]);
        Assert.Equal("3.35", d.DesignCriteria.Single(c => c.Name == "Prédio · vigas principais").Options![CompositeBeamKeys.TransverseSteel]);
        Assert.Equal("true", crit.Options[CompositeBeamKeys.CamberFresh]);
        // Principal travada nas secundárias, continua entre as partes.
        var main = d.Members.Values.Where(m => C(m) == "Prédio · vigas principais" && m.Start.Y == 0 && m.Start.Z == 3.5 && m.Start.X < 8).OrderBy(m => m.Start.X).ToList();
        Assert.Equal(3, main.Count);
        Assert.Equal(EndConnection.Rigid, main[1].ConnectionAtStart);
        Assert.Equal(["lateralBuckling.top"], main[0].Criterion!.Own);

        // Sem mecanismo: o prédio calcula em todas as combinações.
        var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join(" | ", set.Messages.Where(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error).Select(m => m.Text)));
        Assert.Throws<ArgumentException>(() => GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), SpansX, SpansY, Heights, d.Members.Values.First().Section,
            d.Members.Values.First().Section, d.Members.Values.First().Section, d.Members.Values.First().Section, d.Members.Values.First().Material,
            SupportType.Pinned, bracedX: [3]));
    }
    [Fact]
    public void Peso_da_laje_de_steel_deck_entra_no_peso_proprio()
    {
        // Antes, o prédio gerado com steel deck só tinha o peso das barras no peso próprio: o concreto e a fôrma não entravam em
        // caso nenhum. Agora a laje é lançada e a reação do peso próprio soma barras e laje. Peso da laje por metro (conta à
        // mão, NBR 8800:2024, Anexo N): nervura trapezoidal do catálogo, fôrma de aço e 75 mm de concreto a 25 kN/m³.
        var deck = new DeckSlab(FormHeight: 0.075, TopThickness: 0.075, Fck: 25);
        var doc = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), [8], [6], [3.5], S("W 250 x 25,3"), S("W 360 x 44,6"), S("W 250 x 25,3"),
            S("W 200 x 26,6"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned, secondaries: 2, deck: deck).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(doc);
        var g = new LoadCase("G", true) { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var set = Reacao.Editor.Results.AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        var state = set.States.First(x => x.Name == "G").State!;
        var reaction = m.Supports.Sum(x => state.Reaction(x.Node.Id).Fz);

        var sheet = Reacao.Catalogs.Slabs.SlabCatalog.Embedded.SteelDecks.First(x => x.Designation == doc.Plates.Values.First().System!.Product);
        var p = sheet.Pitch!.Value;
        var (b1, b2) = ((p - sheet.RibBaseWidth!.Value) / p, (p - sheet.TopWidth!.Value) / p);
        var steelArea = Reacao.Codes.Nbr.DeckSection.FromCatalog(sheet, sheet.Thicknesses.Min()).Area;
        var slab = ((b1 + b2) / 2 * 0.075 + 0.075) * 25 + steelArea * 77;
        var bars = m.Members.Sum(x => x.Section.Area * x.Material.UnitWeight * x.Length);
        Assert.Equal(bars + slab * 8 * 6, reaction, 0.02 * (bars + slab * 8 * 6));
        Assert.True(slab * 48 > 3 * bars, $"laje {slab * 48:0} kN, barras {bars:0} kN");

        // Aviso ao abrir: o prédio gerado antes, com viga mista e sem a laje lançada, é marcado; o de agora não.
        var fix = Reacao.Editor.Session.SafetyFixes.All.Single(f => f.Name == "1831");
        Assert.False(fix.Applies(ModelBridge.ToModel(doc)));
        Assert.True(fix.Applies(ModelBridge.ToModel(doc with { Plates = doc.Plates.Clear() })));
    }

    [Fact]
    public void Predio_gerado_fica_mais_leve_e_todas_as_barras_atendem()
    {
        var doc = Building();
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: 8, driftRatio: 500, cancellationToken: TestContext.Current.CancellationToken);
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}, {g.Utilization:P0} {(g.Ok ? "" : "NÃO ATENDE")}");
        output.WriteLine($"análises {r.Analyses}, convergiu {r.Converged}, deslocamento {r.Drift:P0} do limite");
        Assert.All(r.Groups, g => Assert.True(g.Ok, g.Name));
        Assert.True(r.Drift <= 1);

        var h = new DocumentHistory(doc);
        Assert.True(h.Execute(r.Edit));
        var forces = GroupOptimizer.Analyze(h.Current)!;
        var model = ModelBridge.ToModel(h.Current);
        var results = GroupOptimizer.Steel(model).Check(model, forces, h.Current.Members.Keys.ToList(), TestContext.Current.CancellationToken);
        var bad = results.Where(x => !(x.Status == CheckStatus.Ok || x.Notes.All(n => n.Id == "SEM_ESFORCOS"))).ToList();
        foreach (var x in bad.Take(8))
            output.WriteLine($"  {x.MemberId} {h.Current.Members[x.MemberId].Criterion?.Name} {h.Current.Members[x.MemberId].Section.Name}: {x.Status} {x.Utilization:P0} "
                + string.Join(" | ", x.Checks.Where(c => c.Utilization > 1).Select(c => $"{c.Id} {c.Utilization:P0}")) + " " + string.Join(" | ", x.Notes.Select(n => n.Id)));
        var mass = Catalogs.Quantities.Quantities.Of(h.Current.Members.Values).Sum(l => l.Mass);
        var area = SpansX.Sum() * SpansY.Sum() * Heights.Length;
        output.WriteLine($"{mass:0} kg, {mass / area:0.0} kg/m²");
        Assert.Empty(bad);
        // Faixa de sanidade de prédio de aço de poucos pavimentos com vigas rotuladas; não é valor de referência.
        Assert.InRange(mass / area, 20, 70);
    }
}
