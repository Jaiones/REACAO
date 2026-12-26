using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Steel deck na tela e no memorial (pendência da Interface B): a conta é do Anexo N (Nbr8800CompositeSlabStrip, testada
// em Codes); aqui se confere que a faixa do cálculo chega com o momento da viga biapoiada, M = q·b·L²/8 (Martha, Análise
// de Estruturas, 2. ed., 2017, cap. 3), e que a faixa que governa vem com o vão e a verificação.
public sealed class DeckSlabChecksTests
{
    private const double L = 3, W = 2.4, Q = 5, E = 26_838_405;

    internal static StructuralModel Deck()
    {
        var m = new StructuralModel();
        var c30 = new Material("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var steel = new Material("A572-50", 2e8, 78.5, 7.7e7);
        var beam = new Section("W 310 x 32,7", 4.2e-3, 6.57e-5, 1.94e-6, 8.5e-8) { Bounds = new SectionBounds(-0.05, 0.05, -0.16, 0.16) };
        var n1 = m.AddNode(1, 0, 0, 0);
        var n2 = m.AddNode(2, 0, W, 0);
        var n3 = m.AddNode(3, L, 0, 0);
        var n4 = m.AddNode(4, L, W, 0);
        foreach (var n in new[] { n1, n2, n3, n4 })
            m.AddSupport(new Support(n, [true, true, true, n == n1, false, n == n1]));
        m.AddMember(new Member(1, n1, n2, beam, steel));
        m.AddMember(new Member(2, n3, n4, beam, steel));
        m.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, W, 0), new Vector3(0, W, 0)], 0.15, c30, 0.4)
        {
            Name = "L1",
            System = new SlabSystem(SlabType.SteelDeck)
            {
                Direction = new Vector3(1, 0, 0), Product = "MF-50", Topping = 0.10, Composite = true, StripWidth = 0.40,
                InertiaPerMeter = 1.1e-4, SelfWeight = 2.1,
            },
        });
        var q = m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        q.Add(new PlatePressure(1, -Q));
        m.AddCombination("ELU", (q, 1.5));
        return m;
    }

    [Fact]
    public void Steel_deck_strip_gets_the_simple_span_moment_and_the_annex_n_checks()
    {
        var model = Deck();
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);

        var row = Assert.Single(SlabChecks.SteelDeck(model, set));
        Assert.Null(row.Error);
        Assert.Equal(6, row.Strips);
        Assert.Equal(L, row.Span, 3);
        Assert.Equal(0.80, row.Data!.SheetThickness, 6); // a chapa mais fina do MF-50
        Assert.Equal(30e3, row.Data.Fck);
        var result = row.Result!;
        Assert.Contains(result.Checks, c => c.Id == "nbr8800.lajemista.momento");
        Assert.Contains(result.Notes, n => n.Id == "SEM_MK");

        // Faixa de 0,40 m, que leva a flexão inteira (a capa em casca fica só com a membrana): M = 1,5·q·b·L²/8 nas
        // faixas de dentro. A da borda livre leva também a capa que sobra até o contorno, presa por um binário com a
        // vizinha: governa e fica acima da conta, e a soma das seis fecha.
        var forces = new ResultDesignForces(set);
        var built = Reacao.Core.Preprocessing.AnalysisModel.Build(model);
        double M(int id) => forces.Stations(id, "ELU").Max(s => Math.Abs(s.My));
        var expected = 1.5 * Q * 0.40 * L * L / 8;
        var inner = built.PlateRibs[1].Single(id => Math.Abs(built.Model.GetMember(id).Start.Y - 1.0) < 1e-6);
        Assert.Equal(expected, M(inner), 0.03 * expected);
        Assert.Equal(6 * expected, built.PlateRibs[1].Sum(M), 0.02 * 6 * expected);
        Assert.True(M(result.MemberId) >= expected);

        // Flecha da faixa de dentro só com a variável Q: 5·q·b·L⁴/(384·E·I), com I = InertiaPerMeter·b (Martha, cap. 3);
        // a faixa que governa vem com a verificação de L/350 (NBR 8800:2024, N.3.2.2).
        var delta = Math.Abs(forces.CaseDeflectionLocal(inner, "Q")!.Value.Z);
        Assert.Equal(5 * Q * L * L * L * L / (384 * E * 1.1e-4), delta, 0.05 * delta);
        var deflection = result.Checks.Single(c => c.Id == "nbr8800.lajemista.flecha");
        Assert.Equal(Math.Abs(forces.CaseDeflectionLocal(result.MemberId, "Q")!.Value.Z) / (L / 350), deflection.Utilization, 9);

        // No memorial, a laje mista entra no quadro com a trilha.
        var doc = Reacao.Editor.Reports.ProjectMemorial.Build(model, set, Reacao.Codes.Memorial.ApostilaLevel.Technical);
        var element = Assert.Single(doc.Elements, e => e.Group == Reacao.Editor.Reports.ProjectMemorial.DeckGroup);
        Assert.StartsWith("Laje L1 (MF-50", element.Name, StringComparison.Ordinal);
        Assert.NotEmpty(element.Checks);
        Assert.Contains("<caption>Lajes mistas (steel deck)</caption>", doc.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void Forca_no_no_dentro_da_laje_tem_a_puncao_verificada()
    {
        // Força de 20 kN num nó no meio da laje (caso Q, fator 1,5): a punção sai com F_Sd = 30 kN (N.3.1.4); sem força
        // concentrada, fica só a nota.
        var model = Deck();
        var plain = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        Assert.Contains(Assert.Single(SlabChecks.SteelDeck(model, plain)).Result!.Notes, n => n.Id == "LAJE_MISTA_PUNCAO");

        var node = model.AddNode(9, L / 2, 1.2, 0);
        model.LoadCases[0].Add(new NodalLoad(node, Fz: -20));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var result = Assert.Single(SlabChecks.SteelDeck(model, set)).Result!;
        var punching = result.Checks.Single(c => c.Id == "nbr8800.lajemista.puncao");
        Assert.Contains(punching.Trail.Symbols, x => x.Name == "F_Sd" && Math.Abs(x.Value - 30) < 1e-9);
        Assert.Contains("nó 9", punching.Trail.Comment, StringComparison.Ordinal);
    }
}
