using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Modelo plano XZ: rótulas, molas, pórticos, peso próprio, cargas projetadas e verificação do modelo.</summary>
public class PlaneModelTests
{
    [Fact]
    public void Viga_Gerber_com_rotula_interna_tem_momento_nulo_na_rotula()
    {
        // Balanço de 4 m engastado + vão de 4 m apoiado, ligados por rótula; P = 10 kN no meio do vão apoiado.
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var h = model.AddPlaneNode(2, 4, 0);
        var b = model.AddPlaneNode(3, 8, 0);
        model.AddMember(Frame(1, a, h, releaseJ: true));
        var m2 = model.AddMember(Frame(2, h, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new MemberPointLoad(m2, LoadDirection.GlobalZ, -10, 2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0, r.InternalForcesAt(1, 4).My, absolute: 1e-9);
        Near(0, r.InternalForcesAt(2, 0).My, absolute: 1e-9);
        Near(5, r.Reaction(3).Fz);
        Near(5, r.Reaction(1).Fz);
        Near(-20, r.Reaction(1).My);
        Near(10, r.InternalForcesAt(2, 2).My);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Barra_axial_com_mola_no_apoio()
    {
        const double p = 100, l = 2, kSpring = 5e5;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(Truss(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b,
            new[] { false, false, true, false, false, false },
            new[] { kSpring, 0, 0, 0, 0, 0 }));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fx: p)));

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
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 4);
        var c = model.AddPlaneNode(3, 6, 4);
        var d = model.AddPlaneNode(4, 6, 0);
        model.AddMember(Frame(1, a, b));
        model.AddMember(Frame(2, b, c));
        model.AddMember(Frame(3, d, c));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(d));
        var lc = model.AddLoadCase(new LoadCase("H").Add(new NodalLoad(b, Fx: 10)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-10, r.Reaction(1).Fx + r.Reaction(4).Fx);
        Near(r.Reaction(1).Fx, r.Reaction(4).Fx, relative: 1e-2); // vigas rígidas: cortantes quase iguais
        Near(-r.Reaction(1).Fz, r.Reaction(4).Fz);
        Near(r.Displacement(2).Ux, r.Displacement(3).Ux, relative: 1e-2); // diferença = encurtamento axial da viga
        Near(0, r.Displacement(2).Uy, absolute: 1e-15);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Peso_proprio_gera_reacoes_de_meia_carga()
    {
        var concrete = new Material("Concreto", 30e6, UnitWeight: 25);
        var section = Section.Plane("20x50", 0.10, 0.2 * Math.Pow(0.5, 3) / 12);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 5, 0);
        model.AddMember(new Member(1, a, b, section, concrete));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(25 * 0.10 * 5 / 2, r.Reaction(1).Fz);
        Near(25 * 0.10 * 5 / 2, r.Reaction(2).Fz);
    }

    [Fact]
    public void Carga_projetada_em_barra_inclinada_usa_o_comprimento_horizontal()
    {
        // Água de telhado: 6 m na horizontal, 2 m de altura; 0,5 kN/m na projeção horizontal.
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 6, 2);
        var m = model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("Q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -0.5, Projected: true)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.5 * 6, r.Reaction(1).Fz + r.Reaction(2).Fz);
        Near(0.5 * 6 / 2, r.Reaction(2).Fz);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Estrutura_hipostatica_gera_erro_de_mecanismo()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 5, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.RollerZ(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -1)));

        var ex = Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, lc));
        Assert.Equal("Ux", ex.DegreeOfFreedom);
    }

    [Fact]
    public void Nos_coincidentes_impedem_o_calculo()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        model.AddPlaneNode(2, 0, 0);
        var b = model.AddPlaneNode(3, 3, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("vazio"));

        var ex = Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, lc));
        Assert.Contains(ex.Issues, i => i.Code == "NOS_COINCIDENTES");
        Assert.Contains(model.Validate(), i => i.Code == "NO_SOLTO" && i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Modelo_plano_recusa_no_e_carga_fora_do_plano()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 3, 0);
        model.AddMember(Frame(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var lateral = model.AddLoadCase(new LoadCase("Fy").Add(new NodalLoad(b, Fy: 1)));

        var ex = Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, lateral));
        Assert.Contains(ex.Issues, i => i.Code == "CARGA_FORA_DO_PLANO");

        model.AddNode(3, 1, 0.5, 0);
        Assert.Contains(model.Validate(), i => i.Code == "FORA_DO_PLANO");
    }

    /// <summary>
    /// O modelo plano é o caso particular do espacial: o mesmo pórtico lançado como modelo espacial, com seção
    /// completa e os graus de liberdade fora do plano impedidos nos apoios, dá os mesmos resultados.
    /// </summary>
    [Fact]
    public void Modelo_plano_e_caso_particular_do_espacial()
    {
        const double gamma = 78.5, kSpring = 4e4;
        (double X, double Z)[] coords = { (0, 0), (0, 4), (5, 5.5), (10, 4), (10, 0) };

        AnalysisResult Solve(bool plane)
        {
            var steel = new Material("Aço", E, gamma, G);
            var section = plane ? Section.Plane("S", A, Iy) : SpaceSection;
            var model = plane ? StructuralModel.Plane() : new StructuralModel();
            var n = coords.Select((c, i) => model.AddPlaneNode(i + 1, c.X, c.Z)).ToArray();

            // Pilar, duas águas (a segunda com rótula na cumeeira), pilar.
            for (var i = 0; i < 4; i++)
            {
                model.AddMember(new Member(i + 1, n[i], n[i + 1], section, steel)
                {
                    ConnectionAtStart = i == 2 ? new EndConnection(My: 0) : EndConnection.Rigid,
                });
            }

            model.AddSupport(Support.Fixed(n[0]));
            model.AddSupport(new Support(n[4],
                new[] { true, true, true, true, false, true },
                new[] { 0, 0, 0, 0, kSpring, 0 }));

            var lc = model.AddLoadCase(new LoadCase("Caso", includeSelfWeight: true)
                .Add(new MemberUniformLoad(model.GetMember(2), LoadDirection.GlobalZ, -6, Projected: true))
                .Add(new MemberDistributedLoad(model.GetMember(3), LoadDirection.LocalZ, -3, -1, 0.5, 4))
                .Add(new MemberPointLoad(model.GetMember(1), LoadDirection.GlobalX, 15, 2.5))
                .Add(new MemberPointMoment(model.GetMember(4), LoadDirection.GlobalY, 7, 1.0))
                .Add(new NodalLoad(n[1], Fx: 20, Fz: -30, My: -12)));
            return LinearStaticAnalysis.Run(model, lc);
        }

        var p = Solve(plane: true);
        var s = Solve(plane: false);

        for (var id = 1; id <= 5; id++)
        {
            Near(s.Displacement(id).Ux, p.Displacement(id).Ux, relative: 1e-8, absolute: 1e-12);
            Near(s.Displacement(id).Uz, p.Displacement(id).Uz, relative: 1e-8, absolute: 1e-12);
            Near(s.Displacement(id).Ry, p.Displacement(id).Ry, relative: 1e-8, absolute: 1e-12);
            Near(0, s.Displacement(id).Uy, absolute: 1e-12);
        }

        for (var id = 1; id <= 4; id++)
        {
            foreach (var t in new[] { 0.0, 0.3, 0.5, 0.8, 1.0 })
            {
                var x = t * 4.0;
                var a = p.InternalForcesAt(id, x);
                var b = s.InternalForcesAt(id, x);
                Near(b.N, a.N, relative: 1e-8, absolute: 1e-7);
                Near(b.Vz, a.Vz, relative: 1e-8, absolute: 1e-7);
                Near(b.My, a.My, relative: 1e-8, absolute: 1e-7);
                Near(0, b.Mz, absolute: 1e-7);
                Near(0, b.T, absolute: 1e-7);
            }
        }

        Assert.True(p.Equilibrium.IsSatisfied());
        Assert.True(s.Equilibrium.IsSatisfied());
    }
}
