using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos de verificação do SAP2000: COMPUTERS AND STRUCTURES. "Analysis Verification Examples for SAP2000 and
/// CSiBridge". 2016, grupo 1 (Frames). Unidades do manual: kip e polegada. Os resultados independentes do manual são
/// cálculos manuais (método da carga unitária, estática ou fórmulas de Timoshenko e de Roark).
/// </summary>
public class SapVerificationTests
{
    private readonly ITestOutputHelper _out;

    public SapVerificationTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Exemplo 1-001 (Frame – General Loading): pórtico isostático de três barras, só com deformação de flexão.
    /// Pilar de 10 ft do apoio fixo (nó 1) ao nó 2; barra inclinada do nó 2 ao nó 3 (8 ft na horizontal, 6 ft na
    /// vertical), onde um rolo impede o deslocamento horizontal; balanço de 4 ft do nó 4 ao nó 2.
    /// E = 3600 ksi, I = 1728 in⁴. Sete carregamentos: peso próprio; carga distribuída e concentrada no balanço;
    /// força e momento equivalentes no nó 2; carga projetada; cargas locais uniformes; trapezoidais; concentrada.
    /// Referência: Uz do nó 3 = −0,02639, 0,06296, 0,06296 e −0,29630 in (casos 1 a 4);
    /// Ux do nó 2 = 0,31250, 0,11556 e 0,00651 in (casos 5 a 7).
    /// </summary>
    [Theory]
    [InlineData(1, -0.02639)]
    [InlineData(2, 0.06296)]
    [InlineData(3, 0.06296)]
    [InlineData(4, -0.29630)]
    [InlineData(5, 0.31250)]
    [InlineData(6, 0.11556)]
    [InlineData(7, 0.00651)]
    public void SAP2000_1_001_carregamentos_gerais(int loadCase, double expected)
    {
        var mat = new Material("1-001", 3600);
        var sec = Section.Plane("1-001", 144 * 1000.0, 1728); // área × 1000: só flexão, como no manual
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 120);
        var n3 = model.AddPlaneNode(3, 96, 192);
        var n4 = model.AddPlaneNode(4, -48, 120);
        var e1 = model.AddMember(new Member(1, n1, n2, sec, mat));
        var e2 = model.AddMember(new Member(2, n2, n3, sec, mat));
        var e3 = model.AddMember(new Member(3, n4, n2, sec, mat));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerX(n3));

        const double perFoot = 1.0 / 12; // kip/ft → kip/in
        var lc = new LoadCase($"Caso {loadCase}");
        switch (loadCase)
        {
            case 1: // peso próprio: 0,15 kip/ft³ × 1 ft² (a área real, não a multiplicada)
                foreach (var e in new[] { e1, e2, e3 })
                {
                    lc.Add(new MemberUniformLoad(e, LoadDirection.GlobalZ, -0.15 * perFoot));
                }

                break;
            case 2:
                lc.Add(new MemberUniformLoad(e3, LoadDirection.GlobalZ, -1.8 * perFoot)).Add(new NodalLoad(n4, Fz: -10));
                break;
            case 3:
                lc.Add(new NodalLoad(n2, Fz: -17.2, My: -54.4 * 12));
                break;
            case 4:
                lc.Add(new MemberUniformLoad(e2, LoadDirection.GlobalZ, -2 * perFoot, Projected: true));
                break;
            case 5:
                lc.Add(new MemberUniformLoad(e1, LoadDirection.GlobalX, 2 * perFoot))
                  .Add(new MemberUniformLoad(e2, LoadDirection.LocalZ, -2 * perFoot));
                break;
            case 6:
                lc.Add(new MemberDistributedLoad(e1, LoadDirection.GlobalX, 0.9984 * perFoot, 0.3744 * perFoot))
                  .Add(new MemberDistributedLoad(e2, LoadDirection.LocalZ, -0.3744 * perFoot, 0));
                break;
            default: // 15 kip perpendicular à barra inclinada, a 4 ft (na horizontal) do nó 3
                lc.Add(new MemberPointLoad(e2, LoadDirection.LocalZ, -15, 60));
                break;
        }

        model.AddLoadCase(lc);
        var r = LinearStaticAnalysis.Run(model, lc);

        var actual = loadCase <= 4 ? r.Displacement(3).Uz : r.Displacement(2).Ux;
        _out.WriteLine($"caso {loadCase}: {actual}");
        Near(expected, actual, relative: 5e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Exemplo 1-003 (Distributed and Concentrated Moments): eixo de 10 in engastado numa ponta, G = 11 150 ksi,
    /// J = 0,09817 in⁴, com nós em 0, 5, 7, 8 e 10 in. Caso 1: torque uniforme de 1 kip·in/in entre 5 e 7 in e
    /// torque de 2 kip·in em 8 in. Caso 2: torque triangular de 0 a 1,5 kip·in/in entre 0 e 5 in e 2 kip·in na ponta.
    /// Referência: reação de −4,0 e −5,75 kip·in; giros de 0,02375 e 0,02558 rad (caso 1) e 0,02421 e 0,02969 rad
    /// (caso 2) nos nós 3 e 5.
    /// </summary>
    [Fact]
    public void SAP2000_1_003_momentos_distribuidos_e_concentrados()
    {
        var mat = new Material("1-003", 28990, 0, 11150);
        var sec = new Section("Eixo", 0.7854, 0.04909, 0.04909, 0.09817);
        var model = new StructuralModel();
        double[] xs = { 0, 5, 7, 8, 10 };
        var nodes = xs.Select((x, i) => model.AddNode(i + 1, x, 0, 0)).ToArray();
        var members = Enumerable.Range(0, 4)
            .Select(i => model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat)))
            .ToArray();
        model.AddSupport(Support.Fixed(nodes[0]));
        var lc1 = model.AddLoadCase(new LoadCase("Caso 1")
            .Add(new MemberDistributedMoment(members[1], LoadDirection.LocalX, 1, 1))
            .Add(new NodalLoad(nodes[3], Mx: 2)));
        var lc2 = model.AddLoadCase(new LoadCase("Caso 2")
            .Add(new MemberDistributedMoment(members[0], LoadDirection.LocalX, 0, 1.5))
            .Add(new NodalLoad(nodes[4], Mx: 2)));

        var r = LinearStaticAnalysis.Run(model, lc1);
        Near(-4.0, r.Reaction(1).Mx, relative: 1e-9);
        Near(0.02375, r.Displacement(3).Rx, relative: 3e-4);
        Near(0.02558, r.Displacement(5).Rx, relative: 3e-4);

        r = LinearStaticAnalysis.Run(model, lc2);
        Near(-5.75, r.Reaction(1).Mx, relative: 1e-9);
        Near(0.02421, r.Displacement(3).Rx, relative: 3e-4);
        Near(0.02969, r.Displacement(5).Rx, relative: 3e-4);
    }

    /// <summary>
    /// Exemplo 1-004 (Rotated Local Axes): balanço de 144 in em W12X106 (I33 = 933 in⁴, I22 = 301 in⁴, E = 29 000 ksi)
    /// com a seção girada 30° em torno do eixo, só flexão. Casos: 0,01 kip/in vertical; 1 kip vertical na ponta;
    /// momento de 240 kip·in na ponta. Referência na ponta (Uy; Uz): (−0,01806; −0,03029), (−0,03345; −0,05610) e
    /// (−0,08361; −0,14024) in.
    /// </summary>
    [Fact]
    public void SAP2000_1_004_eixos_locais_girados()
    {
        var mat = new Material("1-004", 29000, 0, 11200);
        var sec = new Section("W12X106", 31.2, 933, 301, 9.13);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 144, 0, 0);
        var m = model.AddMember(new Member(1, a, b, sec, mat) { RollAngle = Math.PI / 6 });
        model.AddSupport(Support.Fixed(a));
        var cases = new[]
        {
            model.AddLoadCase(new LoadCase("1").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -0.01))),
            model.AddLoadCase(new LoadCase("2").Add(new NodalLoad(b, Fz: -1))),
            model.AddLoadCase(new LoadCase("3").Add(new NodalLoad(b, My: 240))),
        };
        (double Uy, double Uz)[] expected = { (-0.01806, -0.03029), (-0.03345, -0.05610), (-0.08361, -0.14024) };

        for (var i = 0; i < 3; i++)
        {
            var d = LinearStaticAnalysis.Run(model, cases[i]).Displacement(2);
            _out.WriteLine($"caso {i + 1}: Uy={d.Uy} Uz={d.Uz}");
            Near(expected[i].Uy, d.Uy, relative: 3e-4);
            Near(expected[i].Uz, d.Uz, relative: 3e-4);
        }
    }

    /// <summary>
    /// Exemplo 1-005 (Displacement Loading): pórtico de 144 in × 144 in engastado no nó 1, com seis condições no nó 4
    /// (só flexão; E = 29 000 ksi, I = 1728 in⁴):
    /// A, rolo com recalque de −0,5 in: Fz(1) = 6,293 kip, My(1) = 906,250 kip·in;
    /// B, mola vertical de 10 kip/in com terreno descendo 0,2 in: Fz(1) = 1,115, My(1) = 160,492;
    /// C, rolo, com giro de 0,01 rad imposto no engaste do nó 1: Fz(1) = 18,125, My(1) = 2610;
    /// D, só mola de rotação de 80 000 kip·in/rad no nó 4, com giro de 0,01 rad do terreno: My(1) = 473,469, Ry(4) = 0,00408 rad;
    /// E, rolo inclinado (cos θ = 0,8; sen θ = 0,6) e 10 kip no meio da viga: Fz(1) = 5,811, reação normal no rolo 5,236;
    /// F, rolo inclinado com recalque de −1 in na direção normal: Fz(1) = 27,215, My(1) = 3918,919.
    /// </summary>
    [Theory]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    [InlineData("D")]
    [InlineData("E")]
    [InlineData("F")]
    public void SAP2000_1_005_deslocamentos_impostos(string modelName)
    {
        var mat = new Material("1-005", 29000);
        var sec = Section.Plane("1-005", 144.0 * 1000, 1728); // área grande: só flexão
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 144);
        var n3 = model.AddPlaneNode(3, 144, 144);
        var n4 = model.AddPlaneNode(4, 144, 0);
        model.AddMember(new Member(1, n1, n2, sec, mat));
        var beam = model.AddMember(new Member(2, n2, n3, sec, mat));
        model.AddMember(new Member(3, n3, n4, sec, mat));
        model.AddSupport(Support.Fixed(n1));

        // Rolo inclinado: superfície de rolamento a θ da horizontal; só a direção normal (z') é impedida.
        var skew = Support.AxesInclinedInPlaneXZ(Math.Atan2(0.6, 0.8));
        var normalOnly = new[] { false, false, true, false, false, false };
        var lc = new LoadCase(modelName);
        switch (modelName)
        {
            case "A":
                model.AddSupport(Support.RollerZ(n4));
                lc.Add(new SupportDisplacement(n4, Uz: -0.5));
                break;
            case "B":
                model.AddSupport(new Support(n4, new bool[6], new[] { 0, 0, 10.0, 0, 0, 0 }));
                lc.Add(new SupportDisplacement(n4, Uz: -0.2));
                break;
            case "C":
                model.AddSupport(Support.RollerZ(n4));
                lc.Add(new SupportDisplacement(n1, Ry: 0.01));
                break;
            case "D":
                // Só a mola de rotação liga o nó 4 ao terreno; as translações ficam livres.
                model.AddSupport(new Support(n4, new bool[6], new[] { 0, 0, 0, 0, 80000.0, 0 }));
                lc.Add(new SupportDisplacement(n4, Ry: 0.01));
                break;
            case "E":
                model.AddSupport(new Support(n4, normalOnly) { Axes = skew });
                lc.Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -10, 72));
                break;
            default:
                model.AddSupport(new Support(n4, normalOnly) { Axes = skew });
                lc.Add(new SupportDisplacement(n4, Uz: -1));
                break;
        }

        model.AddLoadCase(lc);
        var r = LinearStaticAnalysis.Run(model, lc);

        var fz = Math.Abs(r.Reaction(1).Fz);
        var my = Math.Abs(r.Reaction(1).My);
        var r4 = r.Reaction(4);
        _out.WriteLine($"{modelName}: Fz1={fz} My1={my} Ry4={r.Displacement(4).Ry} R4=({r4.Fx}; {r4.Fz})");
        switch (modelName)
        {
            case "A": Near(6.293, fz, relative: 2e-4); Near(906.250, my, relative: 2e-5); break;
            case "B": Near(1.115, fz, relative: 5e-4); Near(160.492, my, relative: 2e-5); break;
            case "C": Near(18.125, fz, relative: 2e-5); Near(2610.0, my, relative: 2e-5); break;
            case "D": Near(473.469, my, relative: 2e-5); Near(0.00408, Math.Abs(r.Displacement(4).Ry), relative: 2e-3); break;
            case "E":
                Near(5.811, fz, relative: 2e-4);
                Near(5.236, Math.Sqrt(r4.Fx * r4.Fx + r4.Fz * r4.Fz), relative: 2e-4);
                break;
            default: Near(27.215, fz, relative: 2e-5); Near(3918.919, my, relative: 2e-5); break;
        }

        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Exemplo 1-007 (End Releases): pilar de 10 ft engastado, viga de 10 ft até um rolo, 10 kip no meio da viga.
    /// A, cortante liberado na viga junto ao pilar: Fz no engaste = 0 e My = 50 kip·ft;
    /// B, normal liberada no topo do pilar: os mesmos valores;
    /// C, momento liberado na viga junto ao pilar: Fz = 5 kip e My = 0.
    /// </summary>
    [Theory]
    [InlineData("A", 0.0, 600.0)]
    [InlineData("B", 0.0, 600.0)]
    [InlineData("C", 5.0, 0.0)]
    public void SAP2000_1_007_liberacoes_de_extremidade(string modelName, double fz, double my)
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 120);
        var n3 = model.AddPlaneNode(3, 120, 120);
        model.AddMember(new Member(1, n1, n2, PlaneSection, Steel)
        {
            ConnectionAtEnd = modelName == "B" ? new EndConnection(Fx: 0) : EndConnection.Rigid,
        });
        var beam = model.AddMember(new Member(2, n2, n3, PlaneSection, Steel)
        {
            ConnectionAtStart = modelName switch
            {
                "A" => new EndConnection(Fz: 0),
                "C" => new EndConnection(My: 0),
                _ => EndConnection.Rigid,
            },
        });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.RollerZ(n3));
        var lc = model.AddLoadCase(new LoadCase(modelName).Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -10, 60)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(fz, r.Reaction(1).Fz, relative: 1e-9, absolute: 1e-9);
        Near(my, Math.Abs(r.Reaction(1).My), relative: 1e-9, absolute: 1e-7);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Exemplo 1-010 (End Offsets): balanço de 12 ft, seção 12 in × 18 in (I = 5832 in⁴, área de cisalhamento 180 in²),
    /// E = 4320 ksi, G = 1800 ksi, 10 kip na ponta, com flexão e cortante. Trecho rígido junto ao engaste:
    /// sem trecho: Uz = −0,39951 in; 3 in rígidos (offset de 6 in, 50% rígido): −0,37523; 6 in rígidos: −0,35197.
    /// </summary>
    [Theory]
    [InlineData(0.0, -0.39951)]
    [InlineData(3.0, -0.37523)]
    [InlineData(6.0, -0.35197)]
    public void SAP2000_1_010_trecho_rigido(double rigidLength, double expected)
    {
        var mat = new Material("1-010", 4320, 0, 1800);
        var sec = Section.Plane("12x18", 216, 5832, 180);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 144, 0);
        model.AddMember(new Member(1, a, b, sec, mat) { OffsetAtStart = new Vector3(rigidLength, 0, 0) });
        model.AddSupport(Support.Fixed(a));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -10)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(expected, r.Displacement(2).Uz, relative: 2e-5);
    }

    /// <summary>
    /// Exemplo 1-011 (Insertion Point): balanço de 10 ft, seção 12 in × 18 in lançada pelo canto inferior esquerdo, com
    /// os nós 12 in abaixo: o eixo da barra fica 21 in acima e 6 in ao lado da linha dos nós (trechos rígidos).
    /// Caso 1, 10 kip de compressão aplicados no nó da ponta: momentos nulos no engaste e, na barra, 210 e 60 kip·in.
    /// Caso 2, a mesma força aplicada no eixo da barra: 210 e 60 kip·in no engaste e momentos nulos na barra.
    /// </summary>
    [Fact]
    public void SAP2000_1_011_ponto_de_insercao()
    {
        var sec = new Section("12x18", 216, 5832, 2592, 6000);
        var offset = new Vector3(0, 6, 21);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 120, 0, 0);
        var m = model.AddMember(new Member(1, a, b, sec, Steel3D) { OffsetAtStart = offset, OffsetAtEnd = offset });
        model.AddSupport(Support.Fixed(a));
        var atJoint = model.AddLoadCase(new LoadCase("No nó").Add(new NodalLoad(b, Fx: -10)));
        var atAxis = model.AddLoadCase(new LoadCase("No eixo").Add(new MemberPointLoad(m, LoadDirection.LocalX, -10, 120)));

        var r = LinearStaticAnalysis.Run(model, atJoint);
        Near(0, r.Reaction(1).My, absolute: 1e-7);
        Near(0, r.Reaction(1).Mz, absolute: 1e-7);
        Near(210, Math.Abs(r.InternalForcesAt(1, 60).My), relative: 1e-9);
        Near(60, Math.Abs(r.InternalForcesAt(1, 60).Mz), relative: 1e-9);
        Near(-10, r.InternalForcesAt(1, 60).N, relative: 1e-9);

        r = LinearStaticAnalysis.Run(model, atAxis);
        Near(210, Math.Abs(r.Reaction(1).My), relative: 1e-9);
        Near(60, Math.Abs(r.Reaction(1).Mz), relative: 1e-9);
        Near(0, r.InternalForcesAt(1, 60).My, absolute: 1e-7);
        Near(0, r.InternalForcesAt(1, 60).Mz, absolute: 1e-7);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Exemplo 1-013 (Simply Supported Beam on Elastic Foundation): viga biapoiada de 15 ft, seção 36 in × 36 in
    /// (I = 139 968 in⁴), E = 3600 ksi, sobre base de 2400 kip/ft² (3 ft × 800 kip/ft³), com 500 kip no meio.
    /// Referência (Timoshenko, 1956, Problema 3, p. 23): flecha no meio de −0,08933 in e momento de 17 698 kip·in.
    /// O SAP2000 só chega a esses valores com 100 elementos por barra; o Reação usa duas barras.
    /// </summary>
    [Fact]
    public void SAP2000_1_013_viga_biapoiada_sobre_base_elastica()
    {
        var mat = new Material("1-013", 3600);
        var sec = Section.Plane("36x36", 1296, 139968);
        var foundation = new ElasticFoundation(Kz: 2400.0 / 144);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(2, 90, 0);
        var b = model.AddPlaneNode(3, 180, 0);
        model.AddMember(new Member(1, a, c, sec, mat) { Foundation = foundation });
        model.AddMember(new Member(2, c, b, sec, mat) { Foundation = foundation });
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(c, Fz: -500)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-0.08933, r.Displacement(2).Uz, relative: 1e-4);
        Near(17698, Math.Abs(r.InternalForcesAt(1, 90).My), relative: 1e-4);
    }

    /// <summary>
    /// Exemplo 1-018 (Bending, Shear and Axial Deformations in a Rigid Frame): pórtico de 288 in de vão e 144 in de
    /// altura em W8X31 (A = 9,12 in², I = 110 in⁴, área de cisalhamento 2,28 in²), E = 29 900 ksi, G = 11 500 ksi,
    /// apoio fixo num pé e rolo no outro, 0,1 kip/in na viga. Flecha no meio da viga:
    /// −2,77076 in com flexão, cortante e normal; −2,72361 in só com flexão. As parcelas isoladas do manual
    /// (−0,03954 de cortante e −0,00760 de normal) somam a diferença.
    /// </summary>
    [Fact]
    public void SAP2000_1_018_flexao_cortante_e_normal_num_portico()
    {
        double Solve(bool bendingOnly)
        {
            var mat = new Material("1-018", 29900, 0, 11500);
            var sec = bendingOnly ? Section.Plane("W8X31", 9.12e5, 110) : Section.Plane("W8X31", 9.12, 110, 2.28);
            var model = StructuralModel.Plane();
            var n1 = model.AddPlaneNode(1, 0, 0);
            var n2 = model.AddPlaneNode(2, 0, 144);
            var n5 = model.AddPlaneNode(5, 144, 144);
            var n4 = model.AddPlaneNode(4, 288, 144);
            var n3 = model.AddPlaneNode(3, 288, 0);
            model.AddMember(new Member(1, n1, n2, sec, mat));
            model.AddMember(new Member(2, n3, n4, sec, mat));
            var b1 = model.AddMember(new Member(3, n2, n5, sec, mat));
            var b2 = model.AddMember(new Member(4, n5, n4, sec, mat));
            model.AddSupport(Support.Pinned(n1));
            model.AddSupport(Support.RollerZ(n3));
            var lc = model.AddLoadCase(new LoadCase("q")
                .Add(new MemberUniformLoad(b1, LoadDirection.GlobalZ, -0.1))
                .Add(new MemberUniformLoad(b2, LoadDirection.GlobalZ, -0.1)));
            return LinearStaticAnalysis.Run(model, lc).Displacement(5).Uz;
        }

        var all = Solve(bendingOnly: false);
        var bending = Solve(bendingOnly: true);
        _out.WriteLine($"todas={all} flexão={bending}");
        Near(-2.77076, all, relative: 2e-5);
        Near(-2.72361, bending, relative: 2e-5);
        Near(-0.03954 - 0.00760, all - bending, relative: 2e-3);
    }
}
