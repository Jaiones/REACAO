using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Barras de treliça, de seção variável e com empenamento impedido sob a placa: o modelo de análise as divide nos nós
/// da malha (antes ficavam soltas da placa, com observação). Uma placa fina (rigidez desprezível) ao longo de uma
/// barra em balanço não muda a resposta da barra: o deslocamento da ponta dividida confere com o da barra inteira
/// sem placa, que tem solução conhecida (seção variável: integração das rigidezes, Martha, Análise de Estruturas,
/// 2ª ed., cap. 8; empenamento: fator de Vlasov da torção não uniforme, Timoshenko e Gere, Theory of Elastic
/// Stability, 2ª ed., seção 5.10).
/// </summary>
public class MembersUnderPlateTests
{
    private const double L = 4;
    private static readonly Section Root = new("raiz", 2e-2, 8e-4, 2e-4, 6e-5);
    private static readonly Section Tip = new("ponta", 1e-2, 1e-4, 5e-5, 3e-5);

    private static readonly Member[] Kinds =
    [
        new(1, new Node(1, 0, 0, 0), new Node(2, L, 0, 0), SpaceSection, Steel3D, MemberBehavior.Truss),
        new(1, new Node(1, 0, 0, 0), new Node(2, L, 0, 0), Root, Steel3D)
        {
            SectionAtEnd = Tip, InertiaVariation = InertiaVariation.Cubic,
            SectionStations = [new SectionStation(1.3, Root with { Area = 1.6e-2 }), new SectionStation(2.9, Tip)],
        },
        new(1, new Node(1, 0, 0, 0), new Node(2, L, 0, 0), SpaceSection with { WarpingConstant = 2e-7 }, Steel3D)
        {
            WarpingRestraint = WarpingRestraint.Both,
        },
    ];

    private static (double Ux, double Uz, double Rx) Tip_(StructuralModel model, LoadCase load)
    {
        var r = LinearStaticAnalysis.Run(model, load);
        var d = r.Displacement(model.Nodes.Single(n => Math.Abs(n.X - L) < 1e-9 && Math.Abs(n.Y) < 1e-9).Id);
        return (d.Ux, d.Uz, d.Rx);
    }

    private static (StructuralModel Model, LoadCase Load) Cantilever(Member kind, bool plate)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, L, 0, 0);
        model.AddMember(new Member(1, a, b, kind.Section, kind.Material, kind.Behavior)
        {
            SectionAtEnd = kind.SectionAtEnd, SectionStations = kind.SectionStations, InertiaVariation = kind.InertiaVariation,
            WarpingRestraint = kind.WarpingRestraint,
        });
        model.AddSupport(Support.Fixed(a));
        var load = model.AddLoadCase(new LoadCase("P"));
        if (kind.Behavior == MemberBehavior.Truss)
        {
            load.Add(new NodalLoad(b, Fx: 50));
            // A treliça sozinha só resiste na direção do eixo.
            model.AddSupport(new Support(b, [false, true, true, true, true, true]));
        }
        else
        {
            load.Add(new NodalLoad(b, Fz: -5, Mx: 2));
        }

        if (plate)
        {
            // Placa fina de 4 × 1 m colada na barra pela borda y = 0, presa na borda x = 0.
            var thin = new Material("fina", E * 1e-6, 0, G * 1e-6);
            model.SetPlate(new Plate(1, [new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, 1, 0), new Vector3(0, 1, 0)], 0.01, thin, 0.5));
        }

        return (model, load);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Barra_sob_a_placa_e_dividida_e_responde_como_a_inteira(int kindIndex)
    {
        var kind = Kinds[kindIndex];
        var (alone, aloneLoad) = Cantilever(kind, plate: false);
        var expected = Tip_(alone, aloneLoad);

        var (model, _) = Cantilever(kind, plate: true);
        var analysis = AnalysisModel.Build(model);
        Assert.DoesNotContain(analysis.Notes, n => n.Contains("não é dividida"));
        var pieces = analysis.MemberPieces[1];
        Assert.Equal(8, pieces.Count);
        // Nós só da placa (e todos, na treliça, que não tem giro): giros presos, translações livres; a placa fina não
        // tem rigidez à flexão que conte, então isso só tira os giros soltos.
        var truss = kind.Behavior == MemberBehavior.Truss;
        foreach (var x in analysis.Model.Nodes.Where(n => !analysis.Model.Supports.Any(s => ReferenceEquals(s.Node, n))))
        {
            if (x.X < 1e-9)
                analysis.Model.AddSupport(Support.Fixed(x));
            else if (x.Y > 1e-9 || truss)
                analysis.Model.AddSupport(new Support(x, [false, false, false, true, true, true]));
        }

        var actual = Tip_(analysis.Model, analysis.Model.LoadCases[0]);
        Near(expected.Ux, actual.Ux, relative: 1e-3, absolute: 1e-12);
        Near(expected.Uz, actual.Uz, relative: 1e-3, absolute: 1e-12);
        Near(expected.Rx, actual.Rx, relative: 1e-3, absolute: 1e-12);
    }

    /// <summary>A seção no meio de um trecho de inércia cúbica: I^(1/3) linear entre as vizinhas.</summary>
    [Fact]
    public void Secao_no_meio_do_trecho_segue_a_lei_da_inercia()
    {
        var m = Kinds[1];
        var s = m.SectionAt(2.1); // entre 1,3 e 2,9
        var t = (2.1 - 1.3) / 1.6;
        Near(1.6e-2 + t * (Tip.Area - 1.6e-2), s.Area);
        Near(Math.Pow(Math.Cbrt(8e-4) + t * (Math.Cbrt(Tip.InertiaY) - Math.Cbrt(8e-4)), 3), s.InertiaY);
        Assert.Same(Tip, m.SectionAt(2.9));
        Assert.Same(Root, m.SectionAt(0));
    }
}
