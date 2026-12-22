using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Recursos da barra e dos apoios, cada um contra solução fechada: deformação por cortante (Timoshenko),
/// cargas trapezoidais e parciais, momentos na barra, liberações de força, ligações semirrígidas,
/// trechos rígidos, empenamento impedido, apoio inclinado e recalque. Unidades: kN e m.
/// </summary>
public class MemberFeatureTests
{
    private static (StructuralModel Model, Node A, Node B, Member M) PlaneBeam(
        double l, Section? section = null, Material? material = null, Func<Member, Member>? configure = null)
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var member = new Member(1, a, b, section ?? PlaneSection, material ?? Steel);
        var m = model.AddMember(configure?.Invoke(member) ?? member);
        return (model, a, b, m);
    }

    // ---------- Deformação por cortante ----------

    /// <summary>
    /// Viga de Timoshenko em balanço: flecha na ponta = PL³/3EI + PL/(G·As)
    /// (Timoshenko e Gere; mesma parcela de cortante do PFV em Martha, eq. 4.15).
    /// </summary>
    [Fact]
    public void Timoshenko_balanco_soma_a_flecha_de_cortante()
    {
        const double l = 1.2, p = 50, shearArea = 5.0 / 6 * A;
        var (model, a, b, _) = PlaneBeam(l, Section.Plane("S", A, I, shearArea), Steel3D);
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-(p * l * l * l / (3 * EI) + p * l / (G * shearArea)), r.Displacement(2).Uz);
        // A rotação da seção na ponta não muda com o cortante.
        Near(p * l * l / (2 * EI), r.Displacement(2).Ry);
    }

    /// <summary>
    /// Engastamento perfeito com deformação por cortante: uma barra com carga concentrada fora do meio tem que
    /// dar o mesmo resultado que duas barras com nó sob a carga (onde não há engastamento perfeito envolvido).
    /// </summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(4e-3)]
    public void Carga_na_barra_equivale_a_no_sob_a_carga(double shearArea)
    {
        const double l = 2.0, x = 0.7, p = 30;
        var section = Section.Plane("S", A, I, shearArea);

        var one = StructuralModel.Plane();
        var a1 = one.AddPlaneNode(1, 0, 0);
        var b1 = one.AddPlaneNode(2, l, 0);
        var m = one.AddMember(new Member(1, a1, b1, section, Steel3D));
        one.AddSupport(Support.Fixed(a1));
        one.AddSupport(Support.Fixed(b1));
        var lc1 = one.AddLoadCase(new LoadCase("P")
            .Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -p, x))
            .Add(new MemberPointMoment(m, LoadDirection.GlobalY, 12, x)));

        var two = StructuralModel.Plane();
        var a2 = two.AddPlaneNode(1, 0, 0);
        var c2 = two.AddPlaneNode(3, x, 0);
        var b2 = two.AddPlaneNode(2, l, 0);
        two.AddMember(new Member(1, a2, c2, section, Steel3D));
        two.AddMember(new Member(2, c2, b2, section, Steel3D));
        two.AddSupport(Support.Fixed(a2));
        two.AddSupport(Support.Fixed(b2));
        var lc2 = two.AddLoadCase(new LoadCase("P").Add(new NodalLoad(c2, Fz: -p, My: 12)));

        var r1 = LinearStaticAnalysis.Run(one, lc1);
        var r2 = LinearStaticAnalysis.Run(two, lc2);

        foreach (var id in new[] { 1, 2 })
        {
            Near(r2.Reaction(id).Fz, r1.Reaction(id).Fz, relative: 1e-9);
            Near(r2.Reaction(id).My, r1.Reaction(id).My, relative: 1e-9);
        }

        Near(r2.InternalForcesAt(1, 0.3).My, r1.InternalForcesAt(1, 0.3).My, relative: 1e-9);
        Near(r2.InternalForcesAt(2, 0.5).My, r1.InternalForcesAt(1, x + 0.5).My, relative: 1e-9);
        Assert.True(r1.Equilibrium.IsSatisfied());
    }

    // ---------- Cargas ----------

    /// <summary>
    /// Martha, Figura 4.45 (reações de engastamento, West 1989): carga triangular de 0 a q em viga biengastada.
    /// Momentos qL²/30 e qL²/20; reações 3qL/20 e 7qL/20.
    /// </summary>
    [Fact]
    public void Carga_triangular_em_viga_biengastada()
    {
        const double l = 5, q = 18;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, 0, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(3 * q * l / 20, r.Reaction(1).Fz);
        Near(7 * q * l / 20, r.Reaction(2).Fz);
        Near(-q * l * l / 30, r.InternalForcesAt(1, 0).My);
        Near(-q * l * l / 20, r.InternalForcesAt(1, l).My);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>Gere, cap. 4: carga triangular em viga biapoiada. Reações qL/6 e qL/3; M máx = qL²/(9√3) em x = L/√3.</summary>
    [Fact]
    public void Carga_triangular_em_viga_biapoiada()
    {
        const double l = 6, q = 9;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, 0, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(q * l / 6, r.Reaction(1).Fz);
        Near(q * l / 3, r.Reaction(2).Fz);
        var xMax = l / Math.Sqrt(3);
        Near(q * l * l / (9 * Math.Sqrt(3)), r.InternalForcesAt(1, xMax).My);
        Near(0, r.InternalForcesAt(1, xMax).Vz, absolute: 1e-9);
    }

    /// <summary>Estática: carga uniforme num trecho da viga biapoiada (de a até b).</summary>
    [Fact]
    public void Carga_uniforme_parcial_em_viga_biapoiada()
    {
        const double l = 8, q = 10, a0 = 2, b0 = 5;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -q, -q, a0, b0)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var total = q * (b0 - a0);
        var centroid = (a0 + b0) / 2;
        var rb = total * centroid / l;
        var ra = total - rb;
        Near(ra, r.Reaction(1).Fz);
        Near(rb, r.Reaction(2).Fz);
        Near(ra * 1.0, r.InternalForcesAt(1, 1.0).My);
        Near(ra * 4 - q * 2 * 1, r.InternalForcesAt(1, 4.0).My);
        Near(rb * 2, r.InternalForcesAt(1, 6.0).My);
        Near(-rb, r.InternalForcesAt(1, 7.0).Vz);
    }

    /// <summary>
    /// Martha, Figura 4.45: momento concentrado M na viga biengastada, a uma distância a da esquerda (b = L − a).
    /// Momentos de engastamento M·b·(2a − b)/L² e M·a·(2b − a)/L²; cortante 6·M·a·b/L³. No meio do vão: M/4 e 3M/2L.
    /// </summary>
    [Fact]
    public void Momento_concentrado_em_viga_biengastada()
    {
        const double l = 6, mo = 24, x = 4;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var off = model.AddLoadCase(new LoadCase("M fora do meio").Add(new MemberPointMoment(m, LoadDirection.GlobalY, mo, x)));
        var mid = model.AddLoadCase(new LoadCase("M no meio").Add(new MemberPointMoment(m, LoadDirection.GlobalY, mo, l / 2)));

        var r = LinearStaticAnalysis.Run(model, off);
        var bb = l - x;
        Near(mo * bb * (2 * x - bb) / (l * l), Math.Abs(r.Reaction(1).My));
        Near(mo * x * (2 * bb - x) / (l * l), Math.Abs(r.Reaction(2).My));
        Near(6 * mo * x * bb / (l * l * l), Math.Abs(r.Reaction(1).Fz));
        Near(-r.Reaction(1).Fz, r.Reaction(2).Fz);
        // O diagrama de momentos salta M na seção carregada.
        Near(mo, Math.Abs(r.InternalForcesAt(1, x + 1e-9).My - r.InternalForcesAt(1, x - 1e-9).My), relative: 1e-6);
        Assert.True(r.Equilibrium.IsSatisfied());

        r = LinearStaticAnalysis.Run(model, mid);
        Near(mo / 4, Math.Abs(r.Reaction(1).My));
        Near(mo / 4, Math.Abs(r.Reaction(2).My));
        Near(3 * mo / (2 * l), Math.Abs(r.Reaction(1).Fz));
    }

    /// <summary>
    /// Estática: momento distribuído uniforme m em viga biapoiada. As reações formam o binário m·L (valem ±m)
    /// e o momento fletor é nulo em toda a viga, com cortante constante igual a m.
    /// </summary>
    [Fact]
    public void Momento_distribuido_em_viga_biapoiada()
    {
        const double l = 5, mo = 3;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("m").Add(new MemberDistributedMoment(m, LoadDirection.GlobalY, mo, mo)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(mo, Math.Abs(r.Reaction(1).Fz));
        Near(-r.Reaction(1).Fz, r.Reaction(2).Fz);
        foreach (var x in new[] { 0.0, 1.3, 2.5, 4.1, l })
        {
            Near(0, r.InternalForcesAt(1, x).My, absolute: 1e-9);
            Near(mo, Math.Abs(r.InternalForcesAt(1, x).Vz));
        }

        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>Gere, cap. 3: torque distribuído uniforme t no balanço. T no engaste = t·L; giro na ponta = t·L²/2GJ.</summary>
    [Fact]
    public void Torque_distribuido_em_balanco()
    {
        const double l = 3, t = 2;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, l, 0, 0);
        var m = model.AddMember(Frame3(1, a, b));
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("t").Add(new MemberDistributedMoment(m, LoadDirection.LocalX, t, t)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(t * l * l / (2 * G * J), r.Displacement(2).Rx);
        Near(t * l, r.InternalForcesAt(1, 0).T);
        Near(t * l / 2, r.InternalForcesAt(1, l / 2).T);
        Near(-t * l, r.Reaction(1).Mx);
    }

    // ---------- Liberações de força e ligações semirrígidas ----------

    /// <summary>
    /// Balanço de duas barras com ligação semirrígida no nó do meio (a segunda barra presa à primeira por uma mola à
    /// flexão): flecha na ponta = P·L³/(3EI) + P·L₂²/k, porque a mola abre um giro M/k = P·L₂/k no nó, que a segunda
    /// barra leva à ponta (Martha, Análise de Estruturas, 2ª ed., cap. 4, ligação elástica). Com k de 10 a 10¹⁸ vezes
    /// E·I/L, a flecha acompanha a fórmula. Acima de 10⁸ vezes a rigidez da barra a ligação vale como rígida, porque
    /// condensar uma mola tão rígida num nó livre somava e subtraía números muito maiores que a rigidez da barra e
    /// perdia algarismos (pedido #47: pórticos SMF com k = 2·10¹⁸, erro de 4·10⁻⁶ no 1º período).
    /// </summary>
    [Theory]
    [InlineData(10.0)]
    [InlineData(1e4)]
    [InlineData(1e7)]
    [InlineData(1e10)]
    [InlineData(1e12)]
    [InlineData(1e14)]
    [InlineData(1e18)]
    public void Ligacao_semirrigida_no_meio_do_balanco(double ratio)
    {
        const double l1 = 2, l2 = 1.5, p = 10;
        var spring = ratio * E * I / l2;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l1, 0);
        var c = model.AddPlaneNode(3, l1 + l2, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddMember(new Member(2, b, c, PlaneSection, Steel) { ConnectionAtStart = new EndConnection(My: spring) });
        model.AddSupport(Support.Fixed(a));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(c, Fz: -p)));

        var l = l1 + l2;
        var expected = p * l * l * l / (3 * E * I) + p * l2 * l2 / spring;
        Near(-expected, r.Displacement(3).Uz, relative: 1e-10);
    }

    /// <summary>Estática: com a normal liberada numa ponta, toda a carga axial vai para a outra.</summary>
    [Fact]
    public void Liberacao_de_normal_numa_ponta()
    {
        const double l = 4, q = 7;
        var (model, a, b, m) = PlaneBeam(l, configure: x => new Member(x.Id, x.Start, x.End, x.Section, x.Material)
        {
            ConnectionAtEnd = new EndConnection(Fx: 0),
        });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("qx").Add(new MemberUniformLoad(m, LoadDirection.LocalX, q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-q * l, r.Reaction(1).Fx);
        Near(0, r.Reaction(2).Fx, absolute: 1e-9);
        Near(q * l, r.InternalForcesAt(1, 0).N);
        Near(0, r.InternalForcesAt(1, l).N, absolute: 1e-9);
    }

    /// <summary>
    /// Viga engastada numa ponta e com cortante liberado na outra (engaste deslizante), carga uniforme q:
    /// momentos −qL²/3 no engaste e +qL²/6 na ponta deslizante; toda a carga vai para o engaste.
    /// (Gere, cap. 10, pela simetria da viga biengastada de vão 2L.)
    /// </summary>
    [Fact]
    public void Liberacao_de_cortante_numa_ponta()
    {
        const double l = 3, q = 12;
        var (model, a, b, m) = PlaneBeam(l, configure: x => new Member(x.Id, x.Start, x.End, x.Section, x.Material)
        {
            ConnectionAtEnd = new EndConnection(Fz: 0),
        });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(q * l, r.Reaction(1).Fz);
        Near(0, r.Reaction(2).Fz, absolute: 1e-9);
        Near(-q * l * l / 3, r.InternalForcesAt(1, 0).My);
        Near(q * l * l / 6, r.InternalForcesAt(1, l).My);
        Near(0, r.InternalForcesAt(1, l).Vz, absolute: 1e-9);
    }

    /// <summary>
    /// Ligação semirrígida (Pfeil, seção 1.9.3: comportamento entre a rótula e o engaste). Viga com molas de rotação
    /// iguais k nas duas pontas e carga uniforme: M de extremidade = (qL²/12) / (1 + 2EI/(k·L)).
    /// Os limites k → ∞ e k = 0 recaem no engaste e na rótula.
    /// </summary>
    [Theory]
    [InlineData(2e4)]
    [InlineData(1e12)]
    [InlineData(0.0)]
    public void Ligacao_semirrigida_nas_duas_pontas(double k)
    {
        const double l = 6, q = 15;
        var joint = new EndConnection(My: k);
        var (model, a, b, m) = PlaneBeam(l, configure: x => new Member(x.Id, x.Start, x.End, x.Section, x.Material)
        {
            ConnectionAtStart = joint,
            ConnectionAtEnd = joint,
        });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var end = k == 0 ? 0 : q * l * l / 12 / (1 + 2 * EI / (k * l));
        Near(-end, r.InternalForcesAt(1, 0).My, relative: 1e-6, absolute: 1e-9);
        Near(-end, r.InternalForcesAt(1, l).My, relative: 1e-6, absolute: 1e-9);
        Near(q * l * l / 8 - end, r.InternalForcesAt(1, l / 2).My, relative: 1e-6);
        Near(q * l / 2, r.Reaction(1).Fz);
    }

    [Fact]
    public void Liberacoes_que_soltam_a_barra_sao_recusadas()
    {
        // Cortante e momento liberados no início e momento liberado no fim: a barra gira livre em torno da ponta final.
        var (model, a, b, _) = PlaneBeam(4, configure: x => new Member(x.Id, x.Start, x.End, x.Section, x.Material)
        {
            ConnectionAtStart = new EndConnection(Fz: 0, My: 0),
            ConnectionAtEnd = new EndConnection(My: 0),
        });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("vazio"));

        var ex = Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, lc));
        Assert.Contains(ex.Issues, i => i.Code == "LIBERACOES_INSTAVEIS");

        // Normal liberada nas duas pontas: pego já na verificação do modelo.
        var (model2, a2, _, _) = PlaneBeam(4, configure: x => new Member(x.Id, x.Start, x.End, x.Section, x.Material)
        {
            ConnectionAtStart = new EndConnection(Fx: 0),
            ConnectionAtEnd = new EndConnection(Fx: 0),
        });
        model2.AddSupport(Support.Fixed(a2));
        Assert.Contains(model2.Validate(), i => i.Code == "LIBERACAO_NAS_DUAS_PONTAS");
    }

    // ---------- Trechos rígidos ----------

    /// <summary>
    /// Trecho rígido (cinemática de corpo rígido, u = u_nó + θ × offset). Balanço de comprimento L cuja ponta se liga
    /// ao nó J por um braço rígido vertical de altura h; força horizontal P no nó. A barra recebe P de tração e o
    /// momento P·h na ponta: Ux do nó = PL/EA + P·h²·L/EI e Uz do nó = −P·h·L²/2EI.
    /// </summary>
    [Fact]
    public void Trecho_rigido_transmite_forca_e_momento()
    {
        const double l = 3, h = 0.4, p = 25;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, h);
        var m = model.AddMember(new Member(1, a, b, PlaneSection, Steel) { OffsetAtEnd = new Vector3(0, 0, -h) });
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fx: p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(l, m.Length);
        Near(p * l / EA + p * h * h * l / EI, r.Displacement(2).Ux);
        Near(-p * h * l * l / (2 * EI), r.Displacement(2).Uz);
        Near(p, r.InternalForcesAt(1, l / 2).N);
        Near(p * h, Math.Abs(r.InternalForcesAt(1, l / 2).My));
        Near(0, r.InternalForcesAt(1, l / 2).Vz, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Viga entre pilares largos: com trechos rígidos de comprimento c nas duas pontas, a viga biengastada trabalha
    /// com o vão livre L − 2c. Momento de extremidade da barra = q·(L − 2c)²/12.
    /// </summary>
    [Fact]
    public void Trechos_rigidos_reduzem_o_vao_da_viga()
    {
        const double l = 6, c = 0.5, q = 20;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var m = model.AddMember(new Member(1, a, b, PlaneSection, Steel)
        {
            OffsetAtStart = new Vector3(c, 0, 0),
            OffsetAtEnd = new Vector3(-c, 0, 0),
        });
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var clear = l - 2 * c;
        Near(clear, m.Length);
        Near(-q * clear * clear / 12, r.InternalForcesAt(1, 0).My);
        Near(q * clear * clear / 24, r.InternalForcesAt(1, clear / 2).My);
        // No eixo do pilar (nó), o momento inclui o braço do cortante: q·l₀²/12 + (q·l₀/2)·c.
        Near(q * clear * clear / 12 + q * clear / 2 * c, Math.Abs(r.Reaction(1).My));
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    // ---------- Empenamento ----------

    /// <summary>
    /// Torção não uniforme (Vlasov; Timoshenko e Gere, Theory of Elastic Stability): barra com torque constante T e
    /// empenamento impedido. Com λ = √(GJ/ECw), o giro relativo entre as pontas é
    /// (TL/GJ)·(1 − tanh(λL/2)/(λL/2)) com as duas pontas impedidas e (TL/GJ)·(1 − tanh(λL)/(λL)) com uma só.
    /// </summary>
    [Theory]
    [InlineData(WarpingRestraint.None)]
    [InlineData(WarpingRestraint.Start)]
    [InlineData(WarpingRestraint.End)]
    [InlineData(WarpingRestraint.Both)]
    public void Empenamento_impedido_enrijece_a_torcao(WarpingRestraint restraint)
    {
        const double l = 2.0, t = 1.5, cw = 2e-7;
        var section = SpaceSection with { WarpingConstant = cw };
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, a, b, section, Steel3D) { WarpingRestraint = restraint });
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("T").Add(new NodalLoad(b, Mx: t)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var lambda = Math.Sqrt(G * J / (E * cw));
        var reduction = restraint switch
        {
            WarpingRestraint.None => 1.0,
            WarpingRestraint.Both => 1 - Math.Tanh(lambda * l / 2) / (lambda * l / 2),
            _ => 1 - Math.Tanh(lambda * l) / (lambda * l),
        };
        Near(t * l / (G * J) * reduction, r.Displacement(2).Rx);
        Near(t, r.InternalForcesAt(1, l / 2).T);
    }

    /// <summary>
    /// Limite de empenamento dominante (GJ desprezível frente a ECw/L²): a rigidez à torção com as duas pontas
    /// impedidas tende a 12·E·Cw/L³, o análogo da viga biengastada com deslocamento transversal imposto.
    /// </summary>
    [Fact]
    public void Empenamento_dominante_tende_a_12ECw_sobre_L3()
    {
        const double l = 1.0, cw = 1e-3, smallJ = 1e-12;
        var section = SpaceSection with { TorsionConstant = smallJ, WarpingConstant = cw };
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, a, b, section, Steel3D) { WarpingRestraint = WarpingRestraint.Both });
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("T").Add(new NodalLoad(b, Mx: 1)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(1 / (12 * E * cw / (l * l * l)), r.Displacement(2).Rx, relative: 1e-6);
    }

    // ---------- Apoio inclinado e recalque ----------

    /// <summary>
    /// Apoio móvel inclinado (Logan, seções 3.9 e 5.3). Viga biapoiada com P no meio; o apoio da direita rola num
    /// plano inclinado de α. A reação é normal ao plano: vertical P/2, horizontal −(P/2)·tan α, equilibrada no outro apoio.
    /// </summary>
    [Fact]
    public void Apoio_movel_inclinado()
    {
        const double l = 6, p = 40;
        var alpha = Math.PI / 6;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { false, false, true, false, false, false })
        {
            Axes = Support.AxesInclinedInPlaneXZ(alpha),
        });
        var lc = model.AddLoadCase(new LoadCase("P").Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -p, l / 2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(p / 2, r.Reaction(2).Fz);
        Near(-p / 2 * Math.Tan(alpha), r.Reaction(2).Fx);
        Near(p / 2 * Math.Tan(alpha), r.Reaction(1).Fx);
        Near(p / 2, r.Reaction(1).Fz);
        // O nó só se desloca ao longo do plano inclinado: componente normal nula.
        var d = r.Displacement(2);
        Near(0, -Math.Sin(alpha) * d.Ux + Math.Cos(alpha) * d.Uz, absolute: 1e-12);
        Assert.True(Math.Abs(d.Ux) > 0);
        // A viga fica comprimida pela componente horizontal da reação.
        Near(-p / 2 * Math.Tan(alpha), r.InternalForcesAt(1, 1).N);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Recalque de apoio (Martha, seção 2.5 e coeficientes de rigidez da seção 4.4.2). Viga biengastada com
    /// recalque vertical ρ num apoio: momentos 6EIρ/L² e cortantes 12EIρ/L³. Engastada e apoiada: 3EIρ/L² e 3EIρ/L³.
    /// </summary>
    [Fact]
    public void Recalque_em_viga_hiperestatica()
    {
        const double l = 5, rho = 0.01;
        var (model, a, b, _) = PlaneBeam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("ρ").Add(new SupportDisplacement(b, Uz: -rho)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-rho, r.Displacement(2).Uz);
        Near(12 * EI * rho / (l * l * l), r.Reaction(1).Fz);
        Near(-12 * EI * rho / (l * l * l), r.Reaction(2).Fz);
        Near(6 * EI * rho / (l * l), Math.Abs(r.InternalForcesAt(1, 0).My));
        Near(6 * EI * rho / (l * l), Math.Abs(r.InternalForcesAt(1, l).My));
        Near(-r.InternalForcesAt(1, 0).My, r.InternalForcesAt(1, l).My);
        Assert.True(r.Equilibrium.IsSatisfied());

        var (propped, a2, b2, _) = PlaneBeam(l);
        propped.AddSupport(Support.Fixed(a2));
        propped.AddSupport(Support.RollerZ(b2));
        var lc2 = propped.AddLoadCase(new LoadCase("ρ").Add(new SupportDisplacement(b2, Uz: -rho)));
        r = LinearStaticAnalysis.Run(propped, lc2);
        Near(3 * EI * rho / (l * l), Math.Abs(r.Reaction(1).My));
        Near(3 * EI * rho / (l * l * l), Math.Abs(r.Reaction(2).Fz));
    }

    /// <summary>Martha, seção 2.5: em estrutura isostática o recalque só causa movimento de corpo rígido, sem esforços.</summary>
    [Fact]
    public void Recalque_em_viga_isostatica_nao_gera_esforcos()
    {
        const double l = 5, rho = 0.02;
        var (model, a, b, _) = PlaneBeam(l);
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("ρ")
            .Add(new SupportDisplacement(b, Uz: -rho))
            .Add(new SupportDisplacement(b, Ux: 0.5)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-rho, r.Displacement(2).Uz);
        Near(rho / l, r.Displacement(1).Ry);
        Near(0, r.InternalForcesAt(1, l / 2).My, absolute: 1e-9);
        Near(0, r.Reaction(1).Fz, absolute: 1e-9);
        // Ux não está fixo no apoio móvel: o deslocamento imposto ali é ignorado, com aviso.
        Assert.Contains(r.Notes, n => n.Contains("foi ignorado") && n.Contains("Ux"));
    }

    // ---------- Temperatura e variação de comprimento imposta ----------

    /// <summary>
    /// Variação de temperatura (Martha, seção 4.3.1.2). Barra biengastada com aquecimento uniforme ΔT:
    /// N = −E·A·α·ΔT, sem deslocamentos. Em balanço: alongamento α·ΔT·L, sem esforços.
    /// </summary>
    [Fact]
    public void Temperatura_uniforme()
    {
        const double l = 4, alpha = 1.2e-5, dt = 30;
        var mat = new Material("Aço", E, ThermalExpansion: alpha);
        var (model, a, b, m) = PlaneBeam(l, material: mat);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("ΔT").Add(new MemberTemperatureLoad(m, dt)));

        var r = LinearStaticAnalysis.Run(model, lc);
        Near(-EA * alpha * dt, r.InternalForcesAt(1, l / 2).N);
        Near(EA * alpha * dt, r.Reaction(1).Fx);
        Assert.True(r.Equilibrium.IsSatisfied());

        var (free, a2, b2, m2) = PlaneBeam(l, material: mat);
        free.AddSupport(Support.Fixed(a2));
        var lc2 = free.AddLoadCase(new LoadCase("ΔT").Add(new MemberTemperatureLoad(m2, dt)));
        r = LinearStaticAnalysis.Run(free, lc2);
        Near(alpha * dt * l, r.Displacement(2).Ux);
        Near(0, r.InternalForcesAt(1, 1).N, absolute: 1e-9);
    }

    /// <summary>
    /// Gradiente de temperatura g ao longo da altura, face de cima mais quente (Martha, seção 4.3.1.2; Gere, cap. 9).
    /// Biapoiada: curva livre para cima, flecha α·g·L²/8 no meio e nenhum esforço. Em balanço: ponta desce α·g·L²/2.
    /// Biengastada: sem deslocamentos, momento constante E·I·α·g tracionando a face de baixo.
    /// </summary>
    [Fact]
    public void Gradiente_de_temperatura()
    {
        const double l = 6, alpha = 1.0e-5, g = 80; // 80 graus por metro de altura
        var mat = new Material("Aço", E, ThermalExpansion: alpha);

        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, l / 2, 0);
        var n3 = model.AddPlaneNode(3, l, 0);
        var m1 = model.AddMember(new Member(1, n1, n2, PlaneSection, mat));
        var m2 = model.AddMember(new Member(2, n2, n3, PlaneSection, mat));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n3));
        var lc = model.AddLoadCase(new LoadCase("g")
            .Add(new MemberTemperatureLoad(m1, 0, GradientZ: g))
            .Add(new MemberTemperatureLoad(m2, 0, GradientZ: g)));
        var r = LinearStaticAnalysis.Run(model, lc);
        Near(alpha * g * l * l / 8, r.Displacement(2).Uz);
        Near(0, r.InternalForcesAt(1, 1).My, absolute: 1e-9);
        Near(0, r.Reaction(1).Fz, absolute: 1e-9);

        var (cantilever, a, b, m) = PlaneBeam(l, material: mat);
        cantilever.AddSupport(Support.Fixed(a));
        var lcC = cantilever.AddLoadCase(new LoadCase("g").Add(new MemberTemperatureLoad(m, 0, GradientZ: g)));
        r = LinearStaticAnalysis.Run(cantilever, lcC);
        Near(-alpha * g * l * l / 2, r.Displacement(2).Uz);
        Near(0, r.InternalForcesAt(1, 1).My, absolute: 1e-9);

        var (fixedBeam, a2, b2, mf) = PlaneBeam(l, material: mat);
        fixedBeam.AddSupport(Support.Fixed(a2));
        fixedBeam.AddSupport(Support.Fixed(b2));
        var lcF = fixedBeam.AddLoadCase(new LoadCase("g").Add(new MemberTemperatureLoad(mf, 0, GradientZ: g)));
        r = LinearStaticAnalysis.Run(fixedBeam, lcF);
        foreach (var x in new[] { 0.0, 2.0, l })
        {
            Near(EI * alpha * g, r.InternalForcesAt(1, x).My);
        }

        Near(0, r.InternalForcesAt(1, 2).Vz, absolute: 1e-9);
    }

    /// <summary>
    /// Linha elástica dentro da barra sob gradiente de temperatura (mesmas soluções do teste acima, Martha, seção
    /// 4.3.1.2; Gere, cap. 9), agora com uma barra só e lida por <c>DeflectionAt</c>: a curvatura livre −α·g entra na
    /// integração junto com M/EI. Biapoiada: +α·g·L²/8 no meio, sem esforço. Biengastada: M/EI anula a curvatura
    /// livre e a barra fica reta. Em balanço: −α·g·x²/2.
    /// </summary>
    [Fact]
    public void Gradiente_de_temperatura_na_linha_elastica_da_barra()
    {
        const double l = 6, alpha = 1.0e-5, g = 80;
        var mat = new Material("Aço", E, ThermalExpansion: alpha);

        var (simple, a, b, m) = PlaneBeam(l, material: mat);
        simple.AddSupport(Support.Pinned(a));
        simple.AddSupport(Support.RollerZ(b));
        var r = LinearStaticAnalysis.Run(simple, simple.AddLoadCase(new LoadCase("g").Add(new MemberTemperatureLoad(m, 0, GradientZ: g))));
        Near(alpha * g * l * l / 8, r.DeflectionAt(1, l / 2).Uz);

        var (fixedBeam, a2, b2, mf) = PlaneBeam(l, material: mat);
        fixedBeam.AddSupport(Support.Fixed(a2));
        fixedBeam.AddSupport(Support.Fixed(b2));
        r = LinearStaticAnalysis.Run(fixedBeam, fixedBeam.AddLoadCase(new LoadCase("g").Add(new MemberTemperatureLoad(mf, 0, GradientZ: g))));
        Near(0, r.DeflectionAt(1, l / 2).Uz, absolute: 1e-12);

        var (cantilever, a3, _, mc) = PlaneBeam(l, material: mat);
        cantilever.AddSupport(Support.Fixed(a3));
        r = LinearStaticAnalysis.Run(cantilever, cantilever.AddLoadCase(new LoadCase("g").Add(new MemberTemperatureLoad(mc, 0, GradientZ: g))));
        Near(-alpha * g * (l / 2) * (l / 2) / 2, r.DeflectionAt(1, l / 2).Uz);
    }

    /// <summary>
    /// Encurtamento imposto (falta de ajuste, tirante encurtado): barra entre dois apoios fixos encurtada de δ fica
    /// tracionada com N = E·A·δ/L. Material sem α: a carga de temperatura não tem efeito e o resultado avisa.
    /// </summary>
    [Fact]
    public void Encurtamento_imposto_traciona_a_barra()
    {
        const double l = 5, delta = 0.002;
        var (model, a, b, m) = PlaneBeam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("δ")
            .Add(new MemberElongation(m, -delta))
            .Add(new MemberTemperatureLoad(m, 50)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(EA * delta / l, r.InternalForcesAt(1, 1).N);
        Assert.Contains(r.Notes, n => n.Contains("não tem efeito"));
    }

    // ---------- Base elástica ----------

    /// <summary>
    /// Base elástica de Winkler (Hetényi, Beams on Elastic Foundation): viga livre com carga uniforme q afunda
    /// por igual, w = q/k, sem momento nem cortante. O mesmo vale ao longo do eixo com a rigidez Kx.
    /// </summary>
    [Fact]
    public void Base_elastica_com_carga_uniforme_afunda_por_igual()
    {
        const double l = 4, q = 12, kz = 3e4, kx = 5e3, qx = 2;
        var (model, a, b, m) = PlaneBeam(l, configure: x => new Member(x.Id, x.Start, x.End, x.Section, x.Material)
        {
            Foundation = new ElasticFoundation(Kz: kz, Kx: kx),
        });
        // Só a base sustenta a viga; um apoio com mola desprezível evita modelo sem apoios.
        model.AddSupport(new Support(a, new bool[6], new[] { 1e-9, 0, 0, 0, 0, 0 }));
        var lc = model.AddLoadCase(new LoadCase("q")
            .Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -q))
            .Add(new MemberUniformLoad(m, LoadDirection.LocalX, qx)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-q / kz, r.Displacement(1).Uz);
        Near(-q / kz, r.Displacement(2).Uz);
        Near(qx / kx, r.Displacement(2).Ux, relative: 1e-9);
        foreach (var x in new[] { 0.5, 2.0, 3.3 })
        {
            Near(0, r.InternalForcesAt(1, x).My, absolute: 1e-9);
            Near(0, r.InternalForcesAt(1, x).Vz, absolute: 1e-9);
            Near(0, r.InternalForcesAt(1, x).N, absolute: 1e-9);
        }

        Near(q * l, r.FoundationReaction(1).Fz, relative: 1e-9);
        Near(-qx * l, r.FoundationReaction(1).Fx, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    // ---------- Recalque por mola e liberações instáveis ----------

    /// <summary>
    /// Recalque num apoio elástico: o deslocamento imposto é o do terreno e chega à estrutura pela mola
    /// (SAP2000 Basic Analysis Reference, "Spring Displacements"). Barra axial fixa em A e com mola k em B;
    /// o terreno em B desloca u_t: u_B = k·u_t/(EA/L + k) e a reação na mola é −k·(u_B − u_t).
    /// </summary>
    [Fact]
    public void Recalque_transmitido_por_mola()
    {
        const double l = 3, k = 4e5, ground = 0.01;
        var (model, a, b, _) = PlaneBeam(l);
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(new Support(b, new[] { false, false, true, false, false, false }, new[] { k, 0, 0, 0, 0, 0 }));
        var lc = model.AddLoadCase(new LoadCase("terreno").Add(new SupportDisplacement(b, Ux: ground)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var ub = k * ground / (EA / l + k);
        Near(ub, r.Displacement(2).Ux);
        Near(-k * (ub - ground), r.Reaction(2).Fx);
        Near(EA / l * ub, r.InternalForcesAt(1, 1).N);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Combinações instáveis de liberações (SAP2000 Basic Analysis Reference, "Unstable End Releases"): flexão liberada
    /// nas duas pontas com cortante liberado numa delas, no mesmo plano. Pegas já na verificação do modelo.
    /// </summary>
    [Fact]
    public void Verificacao_do_modelo_acusa_liberacoes_instaveis()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        var c = model.AddNode(3, 8, 0, 0);
        model.AddMember(new Member(1, a, b, SpaceSection, Steel3D)
        {
            ConnectionAtStart = new EndConnection(Mz: 0),
            ConnectionAtEnd = new EndConnection(Fy: 0, Mz: 0),
        });
        // Mesmo padrão em planos diferentes não é instável: rótula em torno de z e cortante liberado em z.
        model.AddMember(new Member(2, b, c, SpaceSection, Steel3D)
        {
            ConnectionAtStart = new EndConnection(Mz: 0),
            ConnectionAtEnd = new EndConnection(Fz: 0, Mz: 0),
        });
        model.AddSupport(Support.Fixed(a));

        var unstable = model.Validate().Where(i => i.Code == "LIBERACOES_INSTAVEIS").ToList();

        Assert.Single(unstable);
        Assert.Contains("barra 1", unstable[0].Message);
    }

    /// <summary>
    /// Base elástica que descola (sem tração): viga livre de 12 m sobre a base, com carga concentrada no meio. Na
    /// base que age nos dois sentidos as pontas sobem e a base as puxa; na base de um só lado as pontas descolam.
    /// Conferências: a reação da base equilibra a carga, só há reação onde a viga desce (condição de contato
    /// unilateral) e as pontas sobem mais do que no caso bilateral. Com carga uniforme (viga toda comprimindo a
    /// base) o resultado é o da base comum; com a carga para cima e apoios nas pontas, é o da viga biapoiada.
    /// </summary>
    [Fact]
    public void Base_elastica_de_um_so_lado_descola_onde_a_viga_sobe()
    {
        const double l = 12, k = 20000, p = 100;
        const int count = 10;

        (StructuralModel Model, Node[] Nodes, Member[] Members) Build(FoundationContact contact, bool supports)
        {
            var model = StructuralModel.Plane();
            var nodes = Enumerable.Range(0, count + 1).Select(i => model.AddPlaneNode(i + 1, l * i / count, 0)).ToArray();
            var members = Enumerable.Range(0, count).Select(i => model.AddMember(
                new Member(i + 1, nodes[i], nodes[i + 1], PlaneSection, Steel)
                {
                    Foundation = new ElasticFoundation(Kz: k) { Contact = contact },
                })).ToArray();
            // Só o deslocamento horizontal é impedido; no vertical a viga é livre sobre a base.
            model.AddSupport(Support.RollerX(nodes[0]));
            if (supports)
            {
                model.AddSupport(Support.RollerZ(nodes[^1]));
            }

            return (model, nodes, members);
        }

        var (bilateral, _, _) = Build(FoundationContact.Both, false);
        var (oneSided, nodes, members) = Build(FoundationContact.BelowOnly, false);
        var mid = nodes[count / 2];
        // Cada modelo recebe a carga no seu próprio nó (carga de outro modelo é recusada; issue #4).
        var both = LinearStaticAnalysis.Run(bilateral, new LoadCase("P").Add(new NodalLoad(bilateral.GetNode(mid.Id), Fz: -p)));
        var lifted = LinearStaticAnalysis.Run(oneSided, new LoadCase("P").Add(new NodalLoad(mid, Fz: -p)));

        Assert.True(both.Displacement(1).Uz > 0);
        Assert.True(lifted.Displacement(1).Uz > 1.5 * both.Displacement(1).Uz);
        Assert.Contains(lifted.Notes, n => n.Contains("descolados"));
        Assert.True(lifted.Equilibrium.IsSatisfied());
        var total = members.Sum(m => lifted.FoundationReaction(m.Id).Fz);
        Near(p, total, relative: 1e-9);
        foreach (var m in members)
        {
            // Onde as duas pontas da barra subiram não pode haver reação; onde desceram a base empurra para cima.
            var reaction = lifted.FoundationReaction(m.Id).Fz;
            var up = lifted.Displacement(m.Start.Id).Uz > 0 && lifted.Displacement(m.End.Id).Uz > 0;
            Assert.True(up ? Math.Abs(reaction) < 1e-9 : reaction > -1e-9, $"barra {m.Id}: reação {reaction}");
        }

        // No caso bilateral a base puxa as pontas para baixo.
        Assert.True(both.FoundationReaction(1).Fz < 0);

        // Carga uniforme para baixo: tudo em contato, mesmo resultado da base comum.
        var uniform = new LoadCase("w");
        var uniformBoth = new LoadCase("w");
        for (var i = 0; i < count; i++)
        {
            uniform.Add(new MemberUniformLoad(members[i], LoadDirection.GlobalZ, -7));
            uniformBoth.Add(new MemberUniformLoad(bilateral.GetMember(i + 1), LoadDirection.GlobalZ, -7));
        }

        Near(LinearStaticAnalysis.Run(bilateral, uniformBoth).Displacement(mid.Id).Uz, LinearStaticAnalysis.Run(oneSided, uniform).Displacement(mid.Id).Uz, relative: 1e-9);
        Near(-7.0 / k, LinearStaticAnalysis.Run(oneSided, uniform).Displacement(mid.Id).Uz, relative: 1e-9);

        // Carga para cima com apoios nas pontas: a base não trabalha e sobra a viga biapoiada (5wL⁴/384EI).
        var pinned = StructuralModel.Plane();
        var pn = Enumerable.Range(0, count + 1).Select(i => pinned.AddPlaneNode(i + 1, l * i / count, 0)).ToArray();
        var upward = new LoadCase("para cima");
        for (var i = 0; i < count; i++)
        {
            var m = pinned.AddMember(new Member(i + 1, pn[i], pn[i + 1], PlaneSection, Steel)
            {
                Foundation = new ElasticFoundation(Kz: k) { Contact = FoundationContact.BelowOnly },
            });
            upward.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, 3));
        }

        pinned.AddSupport(Support.Pinned(pn[0]));
        pinned.AddSupport(Support.RollerZ(pn[^1]));
        Near(5 * 3 * Math.Pow(l, 4) / (384 * EI), LinearStaticAnalysis.Run(pinned, upward).Displacement(count / 2 + 1).Uz, relative: 1e-9);
    }

    /// <summary>
    /// Base elástica de um só sentido nas análises que linearizam em torno de um equilíbrio. Viga biapoiada sobre
    /// base que só reage para baixo: com o caso de rigidez empurrando a viga contra a base, a vibração é a da viga
    /// sobre base elástica, ω² = (π⁴·E·I/L⁴ + k)/(ρ·A), e a flambagem é P = π²·E·I/L²·(m² + k·L⁴/(m²·π⁴·E·I))
    /// (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art. 2.10; Hetényi, Beams on Elastic Foundation,
    /// cap. 8); com o caso levantando a viga, valem os resultados sem base (ω² = π⁴·E·I/(ρ·A·L⁴) e a carga de Euler).
    /// Na 2ª ordem, o contato é atualizado junto com o esforço normal.
    /// </summary>
    [Fact]
    public void Base_de_um_so_sentido_em_vibracao_flambagem_e_segunda_ordem()
    {
        const double l = 6, k = 800, rho = 7.85, axialLoad = 500, q = 3;
        const int n = 12;
        var material = new Material("aço", E, 0, 0, 0, rho);
        (StructuralModel Model, List<Member> Members, Node End) Build(FoundationContact? contact)
        {
            var model = StructuralModel.Plane();
            var members = new List<Member>();
            var previous = model.AddPlaneNode(1, 0, 0);
            model.AddSupport(Support.Pinned(previous));
            for (var i = 1; i <= n; i++)
            {
                var node = model.AddPlaneNode(i + 1, l * i / n, 0);
                members.Add(model.AddMember(new Member(i, previous, node, PlaneSection, material)
                {
                    Foundation = contact is { } c ? new ElasticFoundation(Kz: k) { Contact = c } : null,
                }));
                previous = node;
            }

            model.AddSupport(Support.RollerZ(previous));
            return (model, members, previous);
        }

        LoadCase Case(List<Member> members, Node end, double transverse, double axial)
        {
            var lc = new LoadCase("estado");
            foreach (var m in members)
            {
                lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, transverse));
            }

            return axial == 0 ? lc : lc.Add(new NodalLoad(end, Fx: -axial));
        }

        var (oneSided, members1, end1) = Build(FoundationContact.BelowOnly);
        var down = Case(members1, end1, -q, 0);
        var up = Case(members1, end1, q, 0);
        var beam = Math.Pow(Math.PI / l, 4) * EI;
        var pressed = ModalAnalysis.Run(oneSided, 1, new ModalOptions { StiffnessCase = down });
        var liftedModes = ModalAnalysis.Run(oneSided, 1, new ModalOptions { StiffnessCase = up });
        Near(Math.Sqrt((beam + k) / (rho * A)), pressed.Modes[0].AngularFrequency, relative: 2e-4);
        Near(Math.Sqrt(beam / (rho * A)), liftedModes.Modes[0].AngularFrequency, relative: 2e-4);

        var euler = Math.PI * Math.PI * EI / (l * l);
        var onBase = Enumerable.Range(1, 4).Min(m => euler * (m * m + k * Math.Pow(l, 4) / (m * m * Math.Pow(Math.PI, 4) * EI)));
        var bucklingPressed = BucklingAnalysis.Run(oneSided, Case(members1, end1, -q, axialLoad));
        var bucklingLifted = BucklingAnalysis.Run(oneSided, Case(members1, end1, q, axialLoad));
        Near(onBase, bucklingPressed.Modes[0].Factor * axialLoad, relative: 1e-3);
        Near(euler, bucklingLifted.Modes[0].Factor * axialLoad, relative: 1e-3);

        // 2ª ordem: igual ao modelo com base nos dois sentidos (viga apertada) e ao modelo sem base (viga levantada).
        var (twoSided, members2, end2) = Build(FoundationContact.Both);
        var (bare, members3, end3) = Build(null);
        var middle = n / 2 + 1;
        Near(
            PDeltaAnalysis.Run(twoSided, Case(members2, end2, -q, axialLoad)).Displacement(middle).Uz,
            PDeltaAnalysis.Run(oneSided, Case(members1, end1, -q, axialLoad)).Displacement(middle).Uz,
            relative: 1e-9);
        Near(
            PDeltaAnalysis.Run(bare, Case(members3, end3, q, axialLoad)).Displacement(middle).Uz,
            PDeltaAnalysis.Run(oneSided, Case(members1, end1, q, axialLoad)).Displacement(middle).Uz,
            relative: 1e-5); // a barra levantada segue no superelemento de 32 trechos, com a rigidez geométrica de cada trecho (7·10⁻⁷ da cúbica)
    }
}
