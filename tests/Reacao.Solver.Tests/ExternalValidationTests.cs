using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Validação com casos publicados fora dos livros do acervo: enunciados originais da AFNOR (guia de validação da
/// ICAB), manual de validação do Code_Aster (EDF), exemplos de verificação do SAP2000 reproduzidos em relatório da
/// NRC, fórmulas de Kleinlogel para pórticos e soluções de Winkler para estacas. Cada teste cita a fonte e a URL
/// está em docs/benchmarks.md.
/// </summary>
public class ExternalValidationTests
{
    private readonly ITestOutputHelper _out;

    public ExternalValidationTests(ITestOutputHelper output) => _out = output;

    // ---------- AFNOR, com os dados do enunciado original (ICAB, "Guide de validation SSLL") ----------

    /// <summary>
    /// AFNOR SSLL04: pórtico espacial sobre apoios elásticos, com rótula esférica em H. Barras A–D, D–H, H–C e C–B;
    /// A (0; 2; 1), D (0; 0; 1), H (0; 0; 0), C (0; 0; −1), B (2; 0; −1). E = 2,1e11, G = 7,875e10, I = 1e-6 m⁴,
    /// J = 2e-6 m⁴. Em A: UX, UZ e RY impedidos, molas de 52 500 em UY, RX e RZ. Em B: UY, UZ e RX impedidos, molas em
    /// UX, RY e RZ. Carga de −10 000 N em Z no ponto D.
    /// Referência AFNOR (barras incompressíveis; manual do Robot, p. 9): em A, UY = −0,029762 m e RX = 0,16071 rad,
    /// momentos 1562,5, 8437,5 e 3125,0 N·m; em D, UZ = −0,37004 m.
    /// Referência ICAB (A = 0,001 m²): em A, UY = −29,76e-3, RX = 0,16073, RZ = −0,059516; em D, (−0,13887; −29,78e-3; −0,37007).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFNOR_SSLL04_portico_espacial_sobre_apoios_elasticos(bool incompressible)
    {
        var mat = new Material("SSLL04", 2.1e11, 0, 7.875e10);
        // Barras incompressíveis: área de 1 m² (mil vezes a real). Áreas muito maiores degradam a precisão numérica.
        var sec = new Section("SSLL04", incompressible ? 1.0 : 1e-3, 1e-6, 1e-6, 2e-6);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 2, 1);
        var d = model.AddNode(2, 0, 0, 1);
        var h = model.AddNode(3, 0, 0, 0);
        var c = model.AddNode(4, 0, 0, -1);
        var b = model.AddNode(5, 2, 0, -1);
        model.AddMember(new Member(1, a, d, sec, mat));
        // Rótula esférica em H: a barra D–H não transmite nenhum momento ao nó.
        model.AddMember(new Member(2, d, h, sec, mat) { ConnectionAtEnd = new EndConnection(Mx: 0, My: 0, Mz: 0) });
        model.AddMember(new Member(3, h, c, sec, mat));
        model.AddMember(new Member(4, c, b, sec, mat));
        model.AddSupport(new Support(a,
            new[] { true, false, true, false, true, false },
            new[] { 0, 52500.0, 0, 52500, 0, 52500 }));
        model.AddSupport(new Support(b,
            new[] { false, true, true, true, false, false },
            new[] { 52500.0, 0, 0, 0, 52500, 52500 }));
        var lc = model.AddLoadCase(new LoadCase("SSLL04").Add(new NodalLoad(d, Fz: -1e4)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var da = r.Displacement(1);
        var dd = r.Displacement(2);
        var ra = r.Reaction(1);
        if (incompressible)
        {
            Near(-0.029762, da.Uy, relative: 2e-5);
            Near(0.16071, da.Rx, relative: 5e-5);
            Near(-0.37004, dd.Uz, relative: 2e-5);
            Near(8437.5, Math.Abs(ra.Mx), relative: 1e-5);
            Near(1562.5, Math.Abs(ra.My), relative: 1e-5);
            Near(3125.0, Math.Abs(ra.Mz), relative: 1e-5);
        }
        else
        {
            Near(-29.76e-3, da.Uy, relative: 2e-4);
            Near(0.16073, da.Rx, relative: 5e-5);
            Near(-0.059516, da.Rz, relative: 2e-5);
            Near(-0.13887, dd.Ux, relative: 2e-5);
            Near(-29.78e-3, dd.Uy, relative: 2e-4);
            Near(-0.37007, dd.Uz, relative: 2e-5);
        }

        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// AFNOR SSLL10: pórtico com ligações laterais. Quatro barras saem do nó A: AB (4 m, engastada em B,
    /// I = 2,1333e-7 m⁴, −1000 N/m), AC (1 m para cima, rotulada em C, I = 8,3333e-10), AD (1 m para a esquerda,
    /// engastada em D, I = 8,3333e-10, −100 000 N no meio) e AE (2 m para baixo, engastada em E, I = 1,3333e-8).
    /// E = 2e11, barras incompressíveis. Referência: rotação em A de 0,227118 rad; momentos em A de 11 023,72 (AB),
    /// 113,559 (AC), 12 348,588 (AD) e 1211,2994 N·m (AE).
    /// </summary>
    [Fact]
    public void AFNOR_SSLL10_portico_com_ligacoes_laterais()
    {
        var mat = new Material("SSLL10", 2e11);
        Section Bar(double inertia) => Section.Plane($"I = {inertia}", 1e3, inertia);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        var c = model.AddPlaneNode(3, 0, 1);
        var d = model.AddPlaneNode(4, -1, 0);
        var e = model.AddPlaneNode(5, 0, -2);
        var ab = model.AddMember(new Member(1, a, b, Bar(2.13333333333e-7), mat));
        model.AddMember(new Member(2, a, c, Bar(8.33333333333e-10), mat));
        var ad = model.AddMember(new Member(3, a, d, Bar(8.33333333333e-10), mat));
        model.AddMember(new Member(4, a, e, Bar(1.33333333333e-8), mat));
        model.AddSupport(Support.Fixed(b));
        model.AddSupport(Support.Pinned(c));
        model.AddSupport(Support.Fixed(d));
        model.AddSupport(Support.Fixed(e));
        var lc = model.AddLoadCase(new LoadCase("SSLL10")
            .Add(new MemberUniformLoad(ab, LoadDirection.GlobalZ, -1000))
            .Add(new MemberPointLoad(ad, LoadDirection.GlobalZ, -1e5, 0.5)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.227118, Math.Abs(r.Displacement(1).Ry), relative: 1e-5);
        Near(11023.72, Math.Abs(r.InternalForcesAt(1, 0).My), relative: 1e-5);
        Near(113.559, Math.Abs(r.InternalForcesAt(2, 0).My), relative: 1e-5);
        Near(12348.588, Math.Abs(r.InternalForcesAt(3, 0).My), relative: 1e-5);
        Near(1211.2994, Math.Abs(r.InternalForcesAt(4, 0).My), relative: 1e-5);
    }

    /// <summary>
    /// AFNOR SSLL13: viga armada (com tirante). Viga AB de 8 m (A = 0,01516 m², I = 2,174e-4 m⁴, fator de cortante 2,5,
    /// ν = 0,25) com −50 000 N/m; montantes CD e EF (3,48e-3 m²) a 2 m e 6 m, de 0,6 m; tirantes AC, CE e EB
    /// (4,5e-3 m²). O tirante CE é encurtado por temperatura: α = 1e-5 e ΔT = −163. E = 2,1e11.
    /// Referência: tração de 584 584 N em CE, momento de 49 249,5 N·m no meio da viga e flecha de −0,5428e-3 m em D.
    /// </summary>
    [Fact]
    public void AFNOR_SSLL13_viga_armada_com_tirante_encurtado()
    {
        const double e = 2.1e11, g = e / (2 * 1.25);
        var beamMat = new Material("Viga", e, 0, g);
        var rodMat = new Material("Barras", e);
        var tieMat = new Material("Tirante CE", e, ThermalExpansion: 1e-5);
        var beamSec = Section.Plane("Viga", 0.01516, 2.174e-4, 0.01516 / 2.5);
        var post = Section.Plane("Montante", 3.48e-3, 0);
        var tie = Section.Plane("Tirante", 4.5e-3, 0);

        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var d = model.AddPlaneNode(2, 2, 0);
        var h = model.AddPlaneNode(3, 4, 0);
        var f = model.AddPlaneNode(4, 6, 0);
        var b = model.AddPlaneNode(5, 8, 0);
        var c = model.AddPlaneNode(6, 2, -0.6);
        var en = model.AddPlaneNode(7, 6, -0.6);
        var beams = new[]
        {
            model.AddMember(new Member(1, a, d, beamSec, beamMat)),
            model.AddMember(new Member(2, d, h, beamSec, beamMat)),
            model.AddMember(new Member(3, h, f, beamSec, beamMat)),
            model.AddMember(new Member(4, f, b, beamSec, beamMat)),
        };
        model.AddMember(new Member(5, c, d, post, rodMat, MemberBehavior.Truss));
        model.AddMember(new Member(6, en, f, post, rodMat, MemberBehavior.Truss));
        model.AddMember(new Member(7, a, c, tie, rodMat, MemberBehavior.Truss));
        model.AddMember(new Member(8, en, b, tie, rodMat, MemberBehavior.Truss));
        var ce = model.AddMember(new Member(9, c, en, tie, tieMat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = new LoadCase("SSLL13").Add(new MemberTemperatureLoad(ce, -163));
        foreach (var m in beams)
        {
            lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -50e3));
        }

        model.AddLoadCase(lc);
        var r = LinearStaticAnalysis.Run(model, lc);

        _out.WriteLine($"N_CE={r.InternalForcesAt(9, 1).N} M_H={r.InternalForcesAt(2, 2).My} vD={r.Displacement(2).Uz}");
        Near(584584, r.InternalForcesAt(9, 1).N, relative: 1e-4);
        Near(49249.5, Math.Abs(r.InternalForcesAt(2, 2).My), relative: 1e-3);
        Near(-0.5428e-3, r.Displacement(2).Uz, relative: 2e-3);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    // ---------- Code_Aster V3.01.014: SSLL14, os quatro carregamentos em separado ----------

    /// <summary>
    /// Manual de validação do Code_Aster, V3.01.014 (SSLL14): o pórtico de duas águas rotulado nos pés (galpão),
    /// com cada carregamento em separado e solução analítica só de flexão. Vão 20 m, pilares de 8 m, cumeeira a 12 m,
    /// I = 5e-4 m⁴ nos pilares e 2,5e-4 m⁴ nas águas, E = 2,1e11.
    /// Referência por caso (reações no pé esquerdo e deslocamento da cumeeira):
    /// p = −3000 N/m ao longo da água esquerda: HA = 5175,37, VA = 24 233,24, (0,0110476; −0,012422374) m;
    /// F1 = −20 000 N na cumeeira: HA = 4881,487, VA = 10 000, (0; −0,0149733) m;
    /// F2 = −10 000 N horizontal no topo do pilar esquerdo: HA = 5976,297, VA = 4000, (−0,03000956; −0,00299466) m;
    /// M = 100 000 N·m no topo do pilar esquerdo: HA = 4576,394, VA = 5000, (0,0273532; −0,001215646) m.
    /// </summary>
    [Theory]
    [InlineData("p", 5175.37, 24233.24, 0.0110476, -0.012422374)]
    [InlineData("F1", 4881.487, 10000.0, 0.0, -0.0149733)]
    [InlineData("F2", 5976.297, 4000.0, -0.03000956, -0.00299466)]
    [InlineData("M", 4576.394, 5000.0, 0.0273532, -0.001215646)]
    public void CodeAster_SSLL14_galpao_de_duas_aguas_por_carregamento(
        string load, double ha, double va, double dx, double dz)
    {
        var mat = new Material("SSLL14", 2.1e11);
        var column = Section.Plane("Pilar", 1e3, 5e-4); // área grande: só energia de flexão, como na referência
        var rafter = Section.Plane("Água", 1e3, 2.5e-4);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 8);
        var n3 = model.AddPlaneNode(3, 10, 12);
        var n4 = model.AddPlaneNode(4, 20, 8);
        var n5 = model.AddPlaneNode(5, 20, 0);
        model.AddMember(new Member(1, n1, n2, column, mat));
        model.AddMember(new Member(2, n5, n4, column, mat));
        var left = model.AddMember(new Member(3, n2, n3, rafter, mat));
        model.AddMember(new Member(4, n3, n4, rafter, mat));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n5));
        var lc = new LoadCase(load);
        switch (load)
        {
            case "p": lc.Add(new MemberUniformLoad(left, LoadDirection.GlobalZ, -3000)); break;
            case "F1": lc.Add(new NodalLoad(n3, Fz: -20000)); break;
            case "F2": lc.Add(new NodalLoad(n2, Fx: -10000)); break;
            default: lc.Add(new NodalLoad(n2, My: 100000)); break;
        }

        model.AddLoadCase(lc);
        var r = LinearStaticAnalysis.Run(model, lc);

        _out.WriteLine($"{load}: H={r.Reaction(1).Fx} V={r.Reaction(1).Fz} C=({r.Displacement(3).Ux}; {r.Displacement(3).Uz})");
        Near(ha, Math.Abs(r.Reaction(1).Fx), relative: 2e-5);
        Near(va, Math.Abs(r.Reaction(1).Fz), relative: 2e-5);
        Near(dx, r.Displacement(3).Ux, relative: 1e-4, absolute: 1e-7);
        Near(dz, r.Displacement(3).Uz, relative: 1e-4);
    }

    // ---------- SAP2000, Exemplos 1-002 e 1-008 (Analysis Verification Examples; os demais estão em SapVerificationTests) ----------

    /// <summary>
    /// SAP2000, Exemplo 1-002 (temperatura): balanço de 10 in, A = 6 in², I = 4,5 in⁴, E = 29 000 ksi, α = 6,5e-6 /°F.
    /// Caso 1, aquecimento de 20 °F: ponta livre alonga 0,0013 in; com a ponta impedida, força de −22,62 kip.
    /// Caso 3, gradiente de 20 °F/in na altura: ponta livre desloca 0,0065 in; com apoio na ponta, reação de 2,545 kip.
    /// </summary>
    [Fact]
    public void SAP2000_exemplo_1_002_temperatura()
    {
        var mat = new Material("1-002", 29000, ThermalExpansion: 6.5e-6);
        var sec = Section.Plane("1-002", 6, 4.5);

        AnalysisResult Solve(bool restrained, bool gradient)
        {
            var model = StructuralModel.Plane();
            var a = model.AddPlaneNode(1, 0, 0);
            var b = model.AddPlaneNode(2, 10, 0);
            var m = model.AddMember(new Member(1, a, b, sec, mat));
            model.AddSupport(Support.Fixed(a));
            if (restrained)
            {
                // Caso 1: impede o alongamento; caso 3: apoio vertical na ponta.
                model.AddSupport(gradient ? Support.RollerZ(b) : Support.RollerX(b));
            }

            var lc = model.AddLoadCase(new LoadCase("T").Add(gradient
                ? new MemberTemperatureLoad(m, 0, GradientZ: 20)
                : new MemberTemperatureLoad(m, 20)));
            return LinearStaticAnalysis.Run(model, lc);
        }

        Near(0.0013, Solve(false, false).Displacement(2).Ux, relative: 1e-9);
        Near(-22.62, Solve(true, false).Reaction(2).Fx, relative: 1e-9);
        Near(0.0065, Math.Abs(Solve(false, true).Displacement(2).Uz), relative: 1e-9);
        Near(2.545, Math.Abs(Solve(true, true).Reaction(2).Fz), relative: 2e-4);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-008 (liberações parciais): balanço de 24 ft com molas no engaste — rotação
    /// 3 888 000 kip·in/rad e cortante 540 kip/in. A = 540 in², I = 40 500 in⁴, área de cisalhamento 450 in²,
    /// E = 4320 ksi, G = 1800 ksi. Carga uniforme igual a duas vezes o peso próprio (0,15 kip/ft³).
    /// Referência: flecha na ponta de 0,8036 in (cálculo manual) e −0,803641 in (SAP2000), somando flexão, cortante
    /// e as duas molas.
    /// </summary>
    [Fact]
    public void SAP2000_exemplo_1_008_engaste_parcial()
    {
        var mat = new Material("1-008", 4320, 0, 1800);
        var sec = Section.Plane("1-008", 540, 40500, 450);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 288, 0);
        var m = model.AddMember(new Member(1, a, b, sec, mat)
        {
            ConnectionAtStart = new EndConnection(Fz: 540, My: 3888000),
        });
        model.AddSupport(Support.Fixed(a));
        var w = 2 * 0.15 * 540 / 144 / 12; // kip/in
        var lc = model.AddLoadCase(new LoadCase("2 × peso próprio").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -w)));

        var r = LinearStaticAnalysis.Run(model, lc);

        // Cálculo manual: 0,4608 (flexão) + 0,0048 (cortante) + 0,2880 (mola de rotação) + 0,0500 (mola de cortante).
        Near(-0.8036, r.Displacement(2).Uz, relative: 1e-9);
        Near(-0.803641, r.Displacement(2).Uz, relative: 1e-4);
    }

    // ---------- Fórmulas de Kleinlogel para pórticos (galpão de cobertura plana) ----------

    /// <summary>
    /// Fórmulas de Kleinlogel para pórtico retangular com carga uniforme w na viga (New Steel Construction, fev. 2022,
    /// "Portal frames with flexible joints using Kleinlogel-type formulae"). Com k = (Iv/Ip)·(h/L):
    /// pés rotulados: momento no canto = w·L²/(4·(2k + 3));
    /// pés engastados: momento no canto = w·L²/(6·(k + 2)) e no pé = w·L²/(12·(k + 2)).
    /// As fórmulas desprezam a deformação axial.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Kleinlogel_portico_retangular_com_carga_uniforme(bool pinned)
    {
        const double span = 15, height = 6, w = 12, columnI = 2.5e-4, beamI = 4.0e-4;
        var r = SolvePortal(span, height, w, columnI, beamI, footStiffness: pinned ? 0 : double.PositiveInfinity,
            eavesStiffness: double.PositiveInfinity);
        var k = beamI / columnI * height / span;

        var corner = Math.Abs(r.InternalForcesAt(1, height).My);
        var foot = Math.Abs(r.InternalForcesAt(1, 0).My);
        if (pinned)
        {
            Near(w * span * span / (4 * (2 * k + 3)), corner, relative: 1e-6);
            Near(0, foot, absolute: 1e-6);
        }
        else
        {
            Near(w * span * span / (6 * (k + 2)), corner, relative: 1e-6);
            Near(w * span * span / (12 * (k + 2)), foot, relative: 1e-6);
        }

        // Empuxo horizontal no pé: momento no canto menos o do pé, dividido pela altura (com sinais opostos somam).
        var thrust = Math.Abs(r.Reaction(1).Fx);
        Near(pinned ? corner / height : (corner + foot) / height, thrust, relative: 1e-6);
    }

    /// <summary>
    /// Mesma fonte, com ligações flexíveis: mola de rotação kC no pé do pilar e kA na ligação viga–pilar.
    /// KC = 2·E·Ip/(kC·h + 4·E·Ip); KA = kA·h/(kA·h + 2·k·E·Ip);
    /// momento no canto = (w·L²/12)·(2 − KC)·KA/(2 − KC + k·KA); no pé = (w·L²/12)·(1 − 2·KC)·KA/(2 − KC + k·KA).
    /// </summary>
    [Theory]
    [InlineData(4e4, 6e4)]
    [InlineData(0.0, 3e4)]
    [InlineData(1e5, 1e12)]
    public void Kleinlogel_portico_com_ligacoes_flexiveis(double footStiffness, double eavesStiffness)
    {
        const double span = 15, height = 6, w = 12, columnI = 2.5e-4, beamI = 4.0e-4;
        var r = SolvePortal(span, height, w, columnI, beamI, footStiffness, eavesStiffness);
        var k = beamI / columnI * height / span;
        var eic = E * columnI;
        var kc = 2 * eic / (footStiffness * height + 4 * eic);
        var ka = eavesStiffness * height / (eavesStiffness * height + 2 * k * eic);
        var denominator = 2 - kc + k * ka;

        _out.WriteLine($"canto={r.InternalForcesAt(1, height).My} pé={r.InternalForcesAt(1, 0).My}");
        Near(w * span * span / 12 * (2 - kc) * ka / denominator, Math.Abs(r.InternalForcesAt(1, height).My), relative: 1e-5);
        Near(w * span * span / 12 * (1 - 2 * kc) * ka / denominator, Math.Abs(r.InternalForcesAt(1, 0).My), relative: 1e-5, absolute: 1e-6);
    }

    private static AnalysisResult SolvePortal(
        double span, double height, double w, double columnI, double beamI, double footStiffness, double eavesStiffness)
    {
        var column = Section.Plane("Pilar", 1e3, columnI); // área grande: sem deformação axial, como nas fórmulas
        var beam = Section.Plane("Viga", 1e3, beamI);
        var foot = new EndConnection(My: footStiffness);
        var eaves = new EndConnection(My: eavesStiffness);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, height);
        var n3 = model.AddPlaneNode(3, span, height);
        var n4 = model.AddPlaneNode(4, span, 0);
        model.AddMember(new Member(1, n1, n2, column, Steel) { ConnectionAtStart = foot });
        var rafter = model.AddMember(new Member(2, n2, n3, beam, Steel) { ConnectionAtStart = eaves, ConnectionAtEnd = eaves });
        model.AddMember(new Member(3, n4, n3, column, Steel) { ConnectionAtStart = foot });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var lc = model.AddLoadCase(new LoadCase("w").Add(new MemberUniformLoad(rafter, LoadDirection.GlobalZ, -w)));
        return LinearStaticAnalysis.Run(model, lc);
    }

    // ---------- Estacas com carga lateral (modelo de Winkler) ----------

    /// <summary>
    /// Estaca longa em solo de rigidez constante k (Hetényi, 1946; rigidezes de topo em Agapaki, Karatzia e
    /// Mylonakis, 2018): com λ = (k/4EI)^¼, a estaca de topo livre tem rigidez lateral 2·E·I·λ³, isto é,
    /// y0 = 2·H·λ/k, rotação no topo 2·H·λ²/k e momento máximo 0,3224·H/λ na profundidade π/(4λ).
    /// Com o topo impedido de girar, a rigidez dobra: y0 = H·λ/k e momento no topo H/(2λ).
    /// A estaca do teste tem λ·L ≈ 10, o que a torna longa (efeito da ponta da ordem de e^−10).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Estaca_longa_em_solo_de_rigidez_constante(bool fixedHead)
    {
        const double length = 20, diameter = 0.5, ePile = 25e6, k = 20000, load = 100;
        var inertia = Math.PI * Math.Pow(diameter, 4) / 64;
        var lambda = Math.Pow(k / (4 * ePile * inertia), 0.25);
        var (r, model) = SolvePile(length, diameter, ePile, depth => k, load, fixedHead, pieces: 8);

        var head = r.Displacement(1);
        if (fixedHead)
        {
            Near(load * lambda / k, head.Ux, relative: 1e-4);
            Near(load / (2 * lambda), Math.Abs(r.InternalForcesAt(1, 0).My), relative: 1e-4);
        }
        else
        {
            Near(2 * load * lambda / k, head.Ux, relative: 1e-4);
            Near(2 * load * lambda * lambda / k, Math.Abs(head.Ry), relative: 1e-4);

            // Momento máximo em z = π/(4λ): procura a barra que contém essa profundidade.
            var depth = Math.PI / (4 * lambda);
            var piece = length / 8;
            var id = (int)(depth / piece) + 1;
            var m = Math.Abs(r.InternalForcesAt(id, depth - (id - 1) * piece).My);
            Near(Math.Exp(-Math.PI / 4) * Math.Sin(Math.PI / 4) * load / lambda, m, relative: 5e-4);
            Near(0.3224 * load / lambda, m, relative: 1e-3);
        }

        // Toda a carga é equilibrada pela reação do solo.
        var soil = model.Members.Sum(mb => r.FoundationReaction(mb.Id).Fx);
        Near(-load, soil, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Estaca em solo com rigidez crescente com a profundidade (k = nh·z, Reese e Matlock). Exemplo publicado pela
    /// Rocscience (RSPile, "Reese and Matlock pile response to lateral loading in elastic soil"): estaca de 0,6 m de
    /// diâmetro e 7,5 m, E = 31 529 MPa, nh = 30 MN/m³, topo impedido de girar, 200 kN horizontais.
    /// Com T = (EI/nh)^(1/5), Zmax = L/T = 5,13 (valor do artigo). Momento de engastamento no topo: −271,1 kN·m.
    /// O artigo usa coeficientes tabelados para Zmax = 5,0, com três algarismos; o teste aceita 1%.
    /// </summary>
    [Fact]
    public void Estaca_em_solo_de_rigidez_crescente_Reese_Matlock()
    {
        const double length = 7.5, diameter = 0.6, ePile = 31529e3, nh = 30000, load = 200;
        var inertia = Math.PI * Math.Pow(diameter, 4) / 64;
        var t = Math.Pow(ePile * inertia / nh, 0.2);
        Near(5.13, length / t, relative: 2e-3);

        var (r, _) = SolvePile(length, diameter, ePile, depth => nh * depth, load, fixedHead: true, pieces: 6);

        _out.WriteLine($"M topo = {r.InternalForcesAt(1, 0).My}; y0 = {r.Displacement(1).Ux}; H·T = {load * t}");
        Near(271.1, Math.Abs(r.InternalForcesAt(1, 0).My), relative: 1e-2);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Estaca vertical no plano XZ, do topo (0; 0) para baixo, dividida em barras iguais, cada uma com base elástica
    /// de variação linear. A reação lateral do solo age em X, que é o z local da barra que desce.
    /// </summary>
    private static (AnalysisResult Result, StructuralModel Model) SolvePile(
        double length, double diameter, double ePile, Func<double, double> stiffnessAtDepth,
        double load, bool fixedHead, int pieces)
    {
        var mat = new Material("Estaca", ePile);
        var sec = Section.Plane("Estaca", Math.PI * diameter * diameter / 4, Math.PI * Math.Pow(diameter, 4) / 64);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, pieces + 1)
            .Select(i => model.AddPlaneNode(i + 1, 0, -length * i / pieces))
            .ToArray();
        for (var i = 0; i < pieces; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat)
            {
                Foundation = new ElasticFoundation(
                    Kz: stiffnessAtDepth(length * i / pieces),
                    KzEnd: stiffnessAtDepth(length * (i + 1) / pieces)),
            });
        }

        // A ponta só recebe o apoio vertical; o topo fica livre ou impedido de girar.
        model.AddSupport(Support.RollerZ(nodes[^1]));
        if (fixedHead)
        {
            model.AddSupport(new Support(nodes[0], new[] { false, false, false, false, true, false }));
        }

        var lc = model.AddLoadCase(new LoadCase("H").Add(new NodalLoad(nodes[0], Fx: load)));
        return (LinearStaticAnalysis.Run(model, lc), model);
    }
}
