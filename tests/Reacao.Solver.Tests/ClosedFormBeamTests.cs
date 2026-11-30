using Reacao.Core.Model;
using Reacao.Solver.Frame2D;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Vigas com solução fechada (Gere, cap. 9 e 10; Martha, cap. 4). Unidades: kN e m.
/// </summary>
public class ClosedFormBeamTests
{
    [Fact]
    public void Viga_em_balanco_com_carga_na_ponta()
    {
        const double p = 10, l = 4;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, l, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, 0, -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-p * l * l * l / (3 * EI), r.Displacement(2).Uy);
        Near(-p * l * l / (2 * EI), r.Displacement(2).Rz);
        Near(p, r.Reaction(1).Fy);
        Near(p * l, r.Reaction(1).Mz);
        Near(-p * l, r.InternalForcesAt(1, 0).M);
        Near(0, r.InternalForcesAt(1, l).M, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Viga_biapoiada_com_carga_uniforme()
    {
        const double w = 12, l = 6;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerY(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalY, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(w * l / 2, r.Reaction(1).Fy);
        Near(w * l / 2, r.Reaction(2).Fy);
        Near(w * l * l / 8, r.InternalForcesAt(1, l / 2).M);
        Near(w * l / 2, r.InternalForcesAt(1, 0).V);
        Near(0, r.InternalForcesAt(1, l / 2).V, absolute: 1e-9);
        Near(-w * l * l * l / (24 * EI), r.Displacement(1).Rz);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Flecha_no_meio_do_vao_com_no_intermediario()
    {
        const double w = 12, l = 6;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var c = model.AddNode(2, l / 2, 0);
        var b = model.AddNode(3, l, 0);
        var m1 = model.AddMember(Frame(1, a, c));
        var m2 = model.AddMember(Frame(2, c, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerY(b));
        var lc = new LoadCase("q")
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalY, -w))
            .Add(new MemberUniformLoad(m2, LoadDirection.GlobalY, -w));
        model.AddLoadCase(lc);

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-5 * w * l * l * l * l / (384 * EI), r.Displacement(2).Uy);
        Near(w * l * l / 8, r.InternalForcesAt(1, l / 2).M);
        Near(w * l * l / 8, r.InternalForcesAt(2, 0).M);
    }

    [Fact]
    public void Viga_biengastada_com_carga_uniforme()
    {
        const double w = 10, l = 5;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.LocalY, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(w * l * l / 12, r.MemberEnd(1).Mi);
        Near(-w * l * l / 12, r.MemberEnd(1).Mj);
        Near(-w * l * l / 12, r.InternalForcesAt(1, 0).M);
        Near(-w * l * l / 12, r.InternalForcesAt(1, l).M);
        Near(w * l * l / 24, r.InternalForcesAt(1, l / 2).M);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Viga_engastada_e_apoiada_com_carga_uniforme()
    {
        const double w = 8, l = 6;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerY(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalY, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(3 * w * l / 8, r.Reaction(2).Fy);
        Near(5 * w * l / 8, r.Reaction(1).Fy);
        Near(w * l * l / 8, r.Reaction(1).Mz);
        Near(9 * w * l * l / 128, r.InternalForcesAt(1, 5 * l / 8).M);
    }

    [Fact]
    public void Carga_concentrada_fora_do_meio_em_viga_biengastada()
    {
        const double p = 20, l = 6, x = 2;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0);
        var b = model.AddNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new MemberPointLoad(m, LoadDirection.GlobalY, -p, x)));

        var r = LinearStaticAnalysis.Run(model, lc);
        var bb = l - x;

        Near(p * x * bb * bb / (l * l), r.Reaction(1).Mz);
        Near(-p * x * x * bb / (l * l), r.Reaction(2).Mz);
        Near(p * bb * bb * (3 * x + bb) / (l * l * l), r.Reaction(1).Fy);
        Assert.True(r.Equilibrium.IsSatisfied());
    }
}
