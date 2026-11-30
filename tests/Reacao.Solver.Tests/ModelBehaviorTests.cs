using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Solver.Frame2D;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Rótulas, molas, pórticos, peso próprio, cargas projetadas e verificação do modelo.</summary>
public class ModelBehaviorTests
{
    [Fact]
    public void Viga_Gerber_com_rotula_interna_tem_momento_nulo_na_rotula()
    {
        // Balanço de 4 m engastado + vão de 4 m apoiado, ligados por rótula; P = 10 kN no meio do vão apoiado.
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var h = model.AddNode(2, 4, 0);
        var b = model.AddNode(3, 8, 0);
        model.AddMember(Frame(1, a, h, releaseJ: true));
        var m2 = model.AddMember(Frame(2, h, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerY(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new MemberPointLoad(m2, LoadDirection.GlobalY, -10, 2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0, r.InternalForcesAt(1, 4).M, absolute: 1e-9);
        Near(0, r.InternalForcesAt(2, 0).M, absolute: 1e-9);
        Near(5, r.Reaction(3).Fy);
        Near(5, r.Reaction(1).Fy);
        Near(20, r.Reaction(1).Mz);
        Near(10, r.InternalForcesAt(2, 2).M);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Barra_axial_com_mola_no_apoio()
    {
        const double p = 100, l = 2, kSpring = 5e5;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, l, 0);
        model.AddMember(Truss(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, fixUx: false, fixUy: true, fixRz: false, springUx: kSpring));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, p, 0)));

        var r = LinearStaticAnalysis.Run(model, lc);
        var u = p / (EA / l + kSpring);

        Near(u, r.Displacement(2).Ux);
        Near(-kSpring * u, r.Reaction(2).Fx);
        Near(-EA / l * u, r.Reaction(1).Fx);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Portico_engastado_com_carga_lateral_respeita_equilibrio_e_antissimetria()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, 0, 4);
        var c = model.AddNode(3, 6, 4);
        var d = model.AddNode(4, 6, 0);
        model.AddMember(Frame(1, a, b));
        model.AddMember(Frame(2, b, c));
        model.AddMember(Frame(3, d, c));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(d));
        var lc = model.AddLoadCase(new LoadCase("H").Add(new NodalLoad(b, 10, 0)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-10, r.Reaction(1).Fx + r.Reaction(4).Fx);
        Near(r.Reaction(1).Fx, r.Reaction(4).Fx, relative: 1e-2); // vigas rígidas: cortantes quase iguais
        Near(-r.Reaction(1).Fy, r.Reaction(4).Fy);
        Near(r.Displacement(2).Ux, r.Displacement(3).Ux, relative: 1e-2); // diferença = encurtamento axial da viga
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Peso_proprio_gera_reacoes_de_meia_carga()
    {
        var concrete = new Material("Concreto", 30e6, UnitWeight: 25);
        var section = new Section("20x50", 0.10, 0.2 * Math.Pow(0.5, 3) / 12);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, 5, 0);
        model.AddMember(new Member(1, a, b, section, concrete));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerY(b));
        var lc = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(25 * 0.10 * 5 / 2, r.Reaction(1).Fy);
        Near(25 * 0.10 * 5 / 2, r.Reaction(2).Fy);
    }

    [Fact]
    public void Carga_projetada_em_barra_inclinada_usa_o_comprimento_horizontal()
    {
        // Água de telhado: 6 m na horizontal, 2 m de altura; 0,5 kN/m na projeção horizontal.
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, 6, 2);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerY(b));
        var lc = model.AddLoadCase(new LoadCase("Q").Add(new MemberUniformLoad(m, LoadDirection.GlobalY, -0.5, Projected: true)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.5 * 6, r.Reaction(1).Fy + r.Reaction(2).Fy);
        Near(0.5 * 6 / 2, r.Reaction(2).Fy);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Estrutura_hipostatica_gera_erro_de_mecanismo()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, 5, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.RollerY(a));
        model.AddSupport(Support.RollerY(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, 0, -1)));

        var ex = Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, lc));
        Assert.Equal("Ux", ex.DegreeOfFreedom);
    }

    [Fact]
    public void Nos_coincidentes_impedem_o_calculo()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        model.AddNode(2, 0, 0);
        var b = model.AddNode(3, 3, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("vazio"));

        var ex = Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, lc));
        Assert.Contains(ex.Issues, i => i.Code == "NOS_COINCIDENTES");
        Assert.Contains(model.Validate(), i => i.Code == "NO_SOLTO" && i.Severity == IssueSeverity.Warning);
    }
}
