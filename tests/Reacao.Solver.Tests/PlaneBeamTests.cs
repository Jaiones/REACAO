using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Vigas com solução fechada (Gere, caps. 9 e 10; Martha, cap. 4) em modelo plano XZ. Unidades: kN e m.
/// No plano XZ a rotação anti-horária do desenho (X para a direita, Z para cima) é −Ry.
/// </summary>
public class PlaneBeamTests
{
    private static (StructuralModel Model, Node A, Node B, Member M) Beam(double l)
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var m = model.AddMember(Frame(1, a, b));
        return (model, a, b, m);
    }

    [Fact]
    public void Viga_em_balanco_com_carga_na_ponta()
    {
        const double p = 10, l = 4;
        var (model, a, b, _) = Beam(l);
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-p * l * l * l / (3 * EI), r.Displacement(2).Uz);
        Near(p * l * l / (2 * EI), r.Displacement(2).Ry);
        Near(p, r.Reaction(1).Fz);
        Near(-p * l, r.Reaction(1).My);
        Near(-p * l, r.InternalForcesAt(1, 0).My);
        Near(0, r.InternalForcesAt(1, l).My, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Viga_biapoiada_com_carga_uniforme()
    {
        const double w = 12, l = 6;
        var (model, a, b, m) = Beam(l);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(w * l / 2, r.Reaction(1).Fz);
        Near(w * l / 2, r.Reaction(2).Fz);
        Near(w * l * l / 8, r.InternalForcesAt(1, l / 2).My);
        Near(w * l / 2, r.InternalForcesAt(1, 0).Vz);
        Near(0, r.InternalForcesAt(1, l / 2).Vz, absolute: 1e-9);
        Near(w * l * l * l / (24 * EI), r.Displacement(1).Ry);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Flecha_no_meio_do_vao_com_no_intermediario()
    {
        const double w = 12, l = 6;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(2, l / 2, 0);
        var b = model.AddPlaneNode(3, l, 0);
        var m1 = model.AddMember(Frame(1, a, c));
        var m2 = model.AddMember(Frame(2, c, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -w))
            .Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-5 * w * l * l * l * l / (384 * EI), r.Displacement(2).Uz);
        Near(w * l * l / 8, r.InternalForcesAt(1, l / 2).My);
        Near(w * l * l / 8, r.InternalForcesAt(2, 0).My);
    }

    [Fact]
    public void Viga_biengastada_com_carga_uniforme()
    {
        const double w = 10, l = 5;
        var (model, a, b, m) = Beam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.LocalZ, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-w * l * l / 12, r.MemberEnd(1).MyI);
        Near(w * l * l / 12, r.MemberEnd(1).MyJ);
        Near(-w * l * l / 12, r.InternalForcesAt(1, 0).My);
        Near(-w * l * l / 12, r.InternalForcesAt(1, l).My);
        Near(w * l * l / 24, r.InternalForcesAt(1, l / 2).My);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Viga_engastada_e_apoiada_com_carga_uniforme()
    {
        const double w = 8, l = 6;
        var (model, a, b, m) = Beam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(3 * w * l / 8, r.Reaction(2).Fz);
        Near(5 * w * l / 8, r.Reaction(1).Fz);
        Near(-w * l * l / 8, r.Reaction(1).My);
        Near(9 * w * l * l / 128, r.InternalForcesAt(1, 5 * l / 8).My);
    }

    [Fact]
    public void Carga_concentrada_fora_do_meio_em_viga_biengastada()
    {
        const double p = 20, l = 6, x = 2;
        var (model, a, b, m) = Beam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -p, x)));

        var r = LinearStaticAnalysis.Run(model, lc);
        var bb = l - x;

        Near(-p * x * bb * bb / (l * l), r.Reaction(1).My);
        Near(p * x * x * bb / (l * l), r.Reaction(2).My);
        Near(p * bb * bb * (3 * x + bb) / (l * l * l), r.Reaction(1).Fz);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Máximos do diagrama: viga engastada e apoiada com carga uniforme tem momento positivo máximo de 9wL²/128 a
    /// 5L/8 do engaste (Gere, cap. 10); viga biapoiada com carga concentrada tem o máximo sob a carga.
    /// </summary>
    [Fact]
    public void Extremos_do_diagrama_acham_o_maximo_entre_as_secoes()
    {
        const double l = 7, w = 13;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var beam = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("w").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -w)));

        var extremes = r.Extremes(1, divisions: 10);

        Near(9 * w * l * l / 128, extremes.Max.My, relative: 1e-9);
        Near(5 * l / 8, extremes.MaxAt["My"].X, relative: 1e-6);
        Near(-w * l * l / 8, extremes.Min.My, relative: 1e-9);
        Near(0, extremes.MinAt["My"].X, absolute: 1e-12);
        Near(5 * w * l / 8, extremes.Max.Vz, relative: 1e-9);

        var point = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -10, 0.37 * l)));
        var underLoad = point.Extremes(1, divisions: 10);
        Near(point.InternalForcesAt(1, 0.37 * l).My, underLoad.Max.My, relative: 1e-9);
        Near(0.37 * l, underLoad.MaxAt["My"].X, relative: 1e-6);
    }
}
