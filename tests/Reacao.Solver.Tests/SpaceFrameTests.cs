using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pórtico espacial: soluções fechadas (Gere, caps. 2, 3, 9 e 10), eixos locais, liberações, verificação do
/// modelo e mecanismos. Unidades: kN e m.
/// </summary>
public class SpaceFrameTests
{
    private static (StructuralModel Model, Node Tip) Cantilever(double l, double roll = 0, bool vertical = false)
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = vertical ? model.AddNode(2, 0, 0, l) : model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, a, b, SpaceSection, Steel3D) { RollAngle = roll });
        model.AddSupport(Support.Fixed(a));
        return (model, b);
    }

    /// <summary>Gere, cap. 9: flecha PL³/3EI e rotação PL²/2EI na ponta do balanço, nos dois planos de flexão.</summary>
    [Fact]
    public void Balanco_com_carga_na_ponta_flete_em_torno_de_y_e_de_z_com_a_inercia_certa()
    {
        const double l = 3, p = 10;
        var (model, tip) = Cantilever(l);
        var down = model.AddLoadCase(new LoadCase("Fz").Add(new NodalLoad(tip, Fz: -p)));
        var side = model.AddLoadCase(new LoadCase("Fy").Add(new NodalLoad(tip, Fy: p)));

        var r = LinearStaticAnalysis.Run(model, down);
        Near(-p * l * l * l / (3 * E * Iy), r.Displacement(2).Uz);
        Near(p * l * l / (2 * E * Iy), r.Displacement(2).Ry);
        Near(0, r.Displacement(2).Uy, absolute: 1e-12);
        Near(p, r.Reaction(1).Fz);
        Near(-p * l, r.Reaction(1).My);
        // Carga para baixo no balanço traciona a face de cima: My negativo no engaste.
        Near(-p * l, r.InternalForcesAt(1, 0).My);
        Near(p, r.InternalForcesAt(1, l / 2).Vz);
        Near(0, r.InternalForcesAt(1, l).My, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());

        r = LinearStaticAnalysis.Run(model, side);
        Near(p * l * l * l / (3 * E * Iz), r.Displacement(2).Uy);
        Near(p * l * l / (2 * E * Iz), r.Displacement(2).Rz);
        Near(0, r.Displacement(2).Uz, absolute: 1e-12);
        Near(-p * l, r.Reaction(1).Mz);
        // Carga em +y traciona a face −y junto ao engaste: Mz positivo.
        Near(p * l, r.InternalForcesAt(1, 0).Mz);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>Gere, cap. 3: giro de torção φ = TL/GJ; cap. 2: alongamento PL/EA.</summary>
    [Fact]
    public void Balanco_com_torcao_e_tracao_na_ponta()
    {
        const double l = 2.5, t = 4, p = 100;
        var (model, tip) = Cantilever(l);
        var lc = model.AddLoadCase(new LoadCase("T e N").Add(new NodalLoad(tip, Fx: p, Mx: t)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(t * l / (G * J), r.Displacement(2).Rx);
        Near(p * l / (E * A), r.Displacement(2).Ux);
        Near(t, r.InternalForcesAt(1, 1).T);
        Near(p, r.InternalForcesAt(1, 1).N);
        Near(-t, r.Reaction(1).Mx);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>Giro da seção de 90° em torno do eixo: a carga vertical passa a fletir em torno do z local (Iz).</summary>
    [Fact]
    public void Giro_da_secao_troca_a_inercia_que_trabalha()
    {
        const double l = 3, p = 10;
        var (model, tip) = Cantilever(l, roll: Math.PI / 2);
        var lc = model.AddLoadCase(new LoadCase("Fz").Add(new NodalLoad(tip, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-p * l * l * l / (3 * E * Iz), r.Displacement(2).Uz);
        Near(0, r.Displacement(2).Uy, absolute: 1e-12);
    }

    /// <summary>Giro de 30°: flexão oblíqua, pela superposição das flechas nos dois eixos principais.</summary>
    [Fact]
    public void Giro_obliquo_da_secao_gera_flexao_obliqua()
    {
        const double l = 3, p = 10;
        var beta = Math.PI / 6;
        var (model, tip) = Cantilever(l, roll: beta);
        var lc = model.AddLoadCase(new LoadCase("Fz").Add(new NodalLoad(tip, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        // Componentes da carga nos eixos locais: y' = (0, cos β, sen β), z' = (0, −sen β, cos β).
        var c = Math.Cos(beta);
        var s = Math.Sin(beta);
        var dy = -p * s * l * l * l / (3 * E * Iz);
        var dz = -p * c * l * l * l / (3 * E * Iy);
        Near(dy * c - dz * s, r.Displacement(2).Uy);
        Near(dy * s + dz * c, r.Displacement(2).Uz);
    }

    /// <summary>Pilar vertical: y local = Y global e z local = −X global (caso especial do Logan, eq. 5.5.15).</summary>
    [Fact]
    public void Pilar_vertical_usa_Iy_para_carga_em_X_e_Iz_para_carga_em_Y()
    {
        const double h = 4, p = 5;
        var (model, top) = Cantilever(h, vertical: true);
        var x = model.AddLoadCase(new LoadCase("Fx").Add(new NodalLoad(top, Fx: p)));
        var y = model.AddLoadCase(new LoadCase("Fy").Add(new NodalLoad(top, Fy: p)));

        Near(p * h * h * h / (3 * E * Iy), LinearStaticAnalysis.Run(model, x).Displacement(2).Ux);
        Near(p * h * h * h / (3 * E * Iz), LinearStaticAnalysis.Run(model, y).Displacement(2).Uy);

        var axes = model.GetMember(1).LocalAxes();
        Near(1, axes[1, 1]);
        Near(-1, axes[2, 0]);
    }

    /// <summary>
    /// Balanço em L no plano horizontal com carga vertical na ponta: flexão dos dois trechos mais a torção do primeiro.
    /// δ = Pb³/3EI + Pa³/3EI + (Pb)·a·b/GJ (Gere, caps. 3 e 9, por superposição).
    /// </summary>
    [Fact]
    public void Balanco_em_L_fora_do_plano_combina_flexao_e_torcao()
    {
        const double a = 3, b = 2, p = 8;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, a, 0, 0);
        var n3 = model.AddNode(3, a, b, 0);
        model.AddMember(Frame3(1, n1, n2));
        model.AddMember(Frame3(2, n2, n3));
        model.AddSupport(Support.Fixed(n1));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n3, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var expected = p * b * b * b / (3 * E * Iy) + p * a * a * a / (3 * E * Iy) + p * b * a * b / (G * J);
        Near(-expected, r.Displacement(3).Uz);
        Near(p * b, Math.Abs(r.InternalForcesAt(1, a / 2).T));
        Near(-p * a, r.InternalForcesAt(1, 0).My);
        Near(-p * b, r.InternalForcesAt(2, 0).My);
        Near(0, r.InternalForcesAt(2, b / 2).T, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>Martha, seção 4.4.4: viga biengastada com carga uniforme, momentos qL²/12 e qL²/24, no plano x–z local.</summary>
    [Fact]
    public void Viga_biengastada_com_carga_uniforme_vertical()
    {
        const double l = 6, q = 12;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 0, l, 0); // ao longo de Y, para exercitar a rotação de eixos
        var m = model.AddMember(Frame3(1, a, b));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-q * l * l / 12, r.InternalForcesAt(1, 0).My);
        Near(q * l * l / 24, r.InternalForcesAt(1, l / 2).My);
        Near(-q * l * l / 12, r.InternalForcesAt(1, l).My);
        Near(q * l / 2, r.Reaction(1).Fz);
        Near(q * l / 2, r.Reaction(2).Fz);
        Near(0, r.InternalForcesAt(1, l / 2).Mz, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Gere, cap. 10: viga engastada e apoiada, reação 3qL/8 no apoio. A viga é inclinada em planta e a ponta
    /// apoiada tem rótula de flexão, mas ainda transmite torção: o nó fica sem rigidez à rotação em duas direções
    /// inclinadas em relação aos eixos globais, que o solver trava sozinho.
    /// </summary>
    [Fact]
    public void Viga_engastada_e_rotulada_inclinada_em_planta()
    {
        const double q = 10, l = 5;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 4, 0);
        var m = model.AddMember(new Member(1, a, b, SpaceSection, Steel3D) { ConnectionAtEnd = EndConnection.Pinned });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Pinned(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(3 * q * l / 8, r.Reaction(2).Fz);
        Near(5 * q * l / 8, r.Reaction(1).Fz);
        Near(-q * l * l / 8, r.InternalForcesAt(1, 0).My);
        Near(0, r.InternalForcesAt(1, l).My, absolute: 1e-9);
        Near(9 * q * l * l / 128, r.InternalForcesAt(1, 5 * l / 8).My);
        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.Contains(r.Notes, n => n.Contains("2 rotação(ões)"));
    }

    /// <summary>Pórtico espacial com cargas em todas as direções: equilíbrio global de forças e momentos.</summary>
    [Fact]
    public void Portico_espacial_com_cargas_gerais_fecha_o_equilibrio()
    {
        var steel = new Material("Aço", E, 78.5, G);
        var section = SpaceSection with { ShearAreaY = 0.6 * A, ShearAreaZ = 0.4 * A };
        var model = new StructuralModel();
        var b1 = model.AddNode(1, 0, 0, 0);
        var b2 = model.AddNode(2, 6, 0, 0);
        var b3 = model.AddNode(3, 6, 5, 0);
        var b4 = model.AddNode(4, 0, 5, 0);
        var t1 = model.AddNode(5, 0, 0, 3.5);
        var t2 = model.AddNode(6, 6, 0, 4.2);
        var t3 = model.AddNode(7, 6, 5, 3.5);
        var t4 = model.AddNode(8, 0, 5, 4.2);
        Member Bar(int id, Node i, Node j, double roll = 0, EndConnection? atEnd = null, Vector3 offsetI = default) =>
            model.AddMember(new Member(id, i, j, section, steel)
            {
                RollAngle = roll,
                ConnectionAtEnd = atEnd ?? EndConnection.Rigid,
                OffsetAtStart = offsetI,
            });
        Bar(1, b1, t1);
        Bar(2, b2, t2, roll: 0.4);
        Bar(3, b3, t3);
        Bar(4, b4, t4, roll: -1.1);
        var beam = Bar(5, t1, t2, offsetI: new Vector3(0.25, 0, -0.1));
        var beam2 = Bar(6, t2, t3, atEnd: EndConnection.Pinned);
        Bar(7, t3, t4, roll: 0.7, atEnd: new EndConnection(My: 5e3, Fy: 2e5));
        Bar(8, t4, t1);
        model.AddMember(new Member(9, b1, t3, section, steel, MemberBehavior.Truss));
        model.AddSupport(Support.Fixed(b1));
        model.AddSupport(Support.Pinned(b2));
        model.AddSupport(Support.Fixed(b3));
        model.AddSupport(new Support(b4,
            new[] { true, false, true, false, false, true },
            new[] { 0, 2e4, 0, 3e3, 0, 0.0 })
        {
            Axes = Support.AxesInclinedInPlaneXZ(0.3),
        });
        var lc = model.AddLoadCase(new LoadCase("Geral", includeSelfWeight: true)
            .Add(new NodalLoad(t1, 12, -7, -40, 3, -5, 9))
            .Add(new NodalLoad(t3, -4, 15, 0, 0, 6, -2))
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -8, Projected: true))
            .Add(new MemberUniformLoad(beam2, LoadDirection.LocalY, 2.5))
            .Add(new MemberDistributedLoad(model.GetMember(7), LoadDirection.GlobalY, 1.5, 4, 1, 5, Projected: true))
            .Add(new MemberDistributedMoment(model.GetMember(8), LoadDirection.LocalX, 0.8, 0.2))
            .Add(new MemberPointMoment(beam, LoadDirection.GlobalZ, 6, 2.2))
            .Add(new MemberPointLoad(model.GetMember(2), LoadDirection.GlobalX, 9, 1.7))
            .Add(new MemberPointLoad(beam2, LoadDirection.LocalZ, -11, 2.0))
            .Add(new SupportDisplacement(b3, Uz: -0.004, Ry: 0.001)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.True(Math.Abs(r.Equilibrium.AppliedLoads.Fz) > 40);
        Near(-0.004, r.Displacement(3).Uz, relative: 1e-12);
        Near(0.001, r.Displacement(3).Ry, relative: 1e-12);

        // Rótula de flexão na ponta final da barra 6: momentos fletores nulos ali.
        var length = model.GetMember(6).Length;
        var end = r.InternalForcesAt(6, length);
        Near(0, end.My, absolute: 1e-8);
        Near(0, end.Mz, absolute: 1e-8);

        // Esforços de extremidade em equilíbrio com as cargas da barra 6. Na direção z local: carga concentrada
        // de 11 kN mais a componente do peso próprio (γ·A × projeção horizontal de 5 m).
        var e = r.MemberEnd(6);
        Near(-2.5 * length, e.FyI + e.FyJ, relative: 1e-9);
        Near(11 + 78.5 * A * 5, e.FzI + e.FzJ, relative: 1e-9);

        // Os esforços internos calculados a partir da ponta inicial chegam à ponta final com o oposto dos
        // esforços de extremidade em J, em todas as barras (fecha a estática de cada barra com suas cargas).
        foreach (var m in model.Members)
        {
            var j = r.MemberEnd(m.Id);
            var s = r.InternalForcesAt(m.Id, m.Length * (1 + 1e-13));
            Near(j.FxJ, s.N, relative: 1e-8, absolute: 1e-7);
            Near(-j.FyJ, s.Vy, relative: 1e-8, absolute: 1e-7);
            Near(-j.FzJ, s.Vz, relative: 1e-8, absolute: 1e-7);
            Near(j.MxJ, s.T, relative: 1e-8, absolute: 1e-7);
            Near(-j.MyJ, s.My, relative: 1e-8, absolute: 1e-7);
            Near(j.MzJ, s.Mz, relative: 1e-8, absolute: 1e-7);
        }
    }

    /// <summary>Estática: resultantes do peso próprio e da carga por comprimento projetado numa barra inclinada no espaço.</summary>
    [Fact]
    public void Peso_proprio_e_carga_projetada_no_espaco()
    {
        const double gamma = 78.5, q = 4;
        var steel = new Material("Aço", E, gamma, G);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 4, 12);
        var m = model.AddMember(new Member(1, a, b, SpaceSection, steel));
        model.AddSupport(Support.Fixed(a));
        var weight = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true));
        var projected = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q, Projected: true)));

        // Peso = γ·A·L, com L = 13 m.
        Near(gamma * A * 13, LinearStaticAnalysis.Run(model, weight).Reaction(1).Fz);
        // Projeção horizontal da barra = 5 m.
        var r = LinearStaticAnalysis.Run(model, projected);
        Near(q * 5, r.Reaction(1).Fz);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Fact]
    public void Viga_biapoiada_que_gira_livre_em_torno_do_eixo_e_mecanismo()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 5, 0, 0);
        model.AddMember(Frame3(1, a, b));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -1)));

        var ex = Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, lc));
        Assert.StartsWith("R", ex.DegreeOfFreedom);
    }

    [Fact]
    public void Verificacao_do_modelo_espacial_exige_torcao_valida()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 5, 0, 0);
        var c = model.AddNode(3, 5, 0, 3);
        // Sem G: barra de pórtico espacial não tem rigidez à torção definida.
        model.AddMember(new Member(1, a, b, SpaceSection, new Material("Sem G", E)));
        // Torção liberada nas duas pontas.
        model.AddMember(new Member(2, b, c, SpaceSection, Steel3D)
        {
            ConnectionAtStart = new EndConnection(Mx: 0),
            ConnectionAtEnd = new EndConnection(Mx: 0),
        });
        model.AddSupport(Support.Fixed(a));

        var issues = model.Validate();

        Assert.Contains(issues, i => i.Code == "PROPRIEDADE_INVALIDA" && i.Message.Contains("barra de pórtico 1"));
        Assert.Contains(issues, i => i.Code == "LIBERACAO_NAS_DUAS_PONTAS" && i.Message.Contains("torção"));
        var lc = model.AddLoadCase(new LoadCase("P"));
        Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, lc));
    }

    /// <summary>
    /// Grelha em T: a viga secundária engasta-se na principal e a torce (torção de compatibilidade).
    /// Com a torção liberada nas barras da principal junto ao nó, a torção some e a secundária fica rotulada ali.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Grelha_em_T_com_e_sem_torcao_na_viga_principal(bool releaseTorsion)
    {
        // Viga principal biengastada ao longo de X; viga secundária sai do meio, ao longo de Y, até um engaste.
        var release = releaseTorsion ? new EndConnection(Mx: 0) : EndConnection.Rigid;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 3, 0, 0);
        var n3 = model.AddNode(3, 6, 0, 0);
        var n4 = model.AddNode(4, 3, 4, 0);
        model.AddMember(new Member(1, n1, n2, SpaceSection, Steel3D) { ConnectionAtEnd = release });
        model.AddMember(new Member(2, n2, n3, SpaceSection, Steel3D) { ConnectionAtStart = release });
        var sec = model.AddMember(Frame3(3, n2, n4));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n3));
        model.AddSupport(Support.Fixed(n4));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(sec, LoadDirection.GlobalZ, -10)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var t1 = r.InternalForcesAt(1, 1).T;
        var t2 = r.InternalForcesAt(2, 1).T;
        var mNode = r.InternalForcesAt(3, 0).My;
        if (releaseTorsion)
        {
            Near(0, t1, absolute: 1e-9);
            Near(0, t2, absolute: 1e-9);
            Near(0, mNode, absolute: 1e-9);
        }
        else
        {
            // Por simetria, metade do momento negativo da secundária vai para cada lado da principal, como torção.
            Assert.True(Math.Abs(t1) > 0.1);
            Near(t1, -t2, relative: 1e-9);
            Assert.True(mNode < 0);
            Near(Math.Abs(mNode), Math.Abs(t1) + Math.Abs(t2), relative: 1e-9);
        }

        // As cortantes das duas metades da principal e a da secundária fecham a carga de 10 kN/m × 4 m.
        Near(40, r.Reaction(1).Fz + r.Reaction(3).Fz + r.Reaction(4).Fz, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Torque_on_a_bar_with_torsion_released_at_one_end_goes_to_the_other(bool atStart)
    {
        // Biengastada na torção, solta numa ponta: a estática leva todo o torque à ponta presa, desenhada a barra como for.
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 2, 0, 0));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var free = new EndConnection(Mx: 0, My: 0, Mz: 0);
        var m = new Member(1, a, b, new Section("s", 5e-3, 1e-4, 1e-5, 1e-7), new Material("aço", 200e6, 0.3, 0))
        {
            ConnectionAtStart = atStart ? free : EndConnection.Rigid,
            ConnectionAtEnd = atStart ? EndConnection.Rigid : free,
        };
        model.AddMember(m);
        var q = new LoadCase("Q");
        q.Add(new MemberPointMoment(m, LoadDirection.LocalX, 3, 0.7));
        q.Add(new MemberDistributedMoment(m, LoadDirection.LocalX, 1, 1, 0, 2));
        model.AddLoadCase(q);

        var r = LinearStaticAnalysis.Run(model, q);

        Assert.Equal(atStart ? 0 : -5, r.Reaction(1).Mx, 9);
        Assert.Equal(atStart ? -5 : 0, r.Reaction(2).Mx, 9);
        Assert.Equal(atStart ? -0.5 : 4.5, r.InternalForcesAt(1, 0.5).T, 9);
        Assert.Equal(atStart ? -4 : 1, r.InternalForcesAt(1, 1).T, 9);
    }
}
