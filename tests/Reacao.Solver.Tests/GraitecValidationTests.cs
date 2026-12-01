using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Casos do guia de validação do Advance Design (GRAITEC, "Guide de validation Advance Structure", versão 2.1,
/// 9 de janeiro de 2007). A maior parte dos casos do guia são os da AFNOR (SFM, "Guide de validation des progiciels
/// de calcul de structures", 1990) com os resultados do solver CM2; os outros são testes internos da GRAITEC, do
/// NAFEMS e de livros. Cada teste cita o número do caso e a página do guia e compara com o valor de referência do
/// guia; o valor do Advance Structure 2.1 (AS 2.1) vai na saída do teste para comparação.
/// Margens do guia (item 1.4): estática 2%, dinâmica, flambagem e sísmica 5%.
/// Os casos do guia que repetem dados da AFNOR já cobertos em <see cref="AfnorBenchmarkTests"/>,
/// <see cref="AfnorPlateShellSolidTests"/> e <see cref="ExternalValidationTests"/> não são repetidos aqui; a lista
/// está em docs/benchmarks.md.
/// </summary>
public partial class GraitecValidationTests
{
    private readonly ITestOutputHelper _out;

    public GraitecValidationTests(ITestOutputHelper output) => _out = output;

    private static Material Iso(double e, double nu, double density = 0, double alpha = 0, double weight = 0) =>
        new("isotrópico", e, weight, e / (2 * (1 + nu)), alpha, density);

    private static Support Fix(Node n, bool ux = false, bool uy = false, bool uz = false, bool rx = false, bool ry = false, bool rz = false) =>
        new(n, new[] { ux, uy, uz, rx, ry, rz });

    private static Support Spring(Node n, double ux = 0, double uy = 0, double uz = 0) =>
        new(n, new bool[6], new[] { ux, uy, uz, 0, 0, 0 });

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    /// <summary>Escreve a comparação e devolve o erro relativo.</summary>
    private double Report(string test, string quantity, double reference, double reacao, double? advance = null)
    {
        var error = reference == 0 ? reacao : (reacao - reference) / Math.Abs(reference);
        var asText = advance is { } a ? $" | AS 2.1 {a:G6}" : string.Empty;
        _out.WriteLine($"{test} | {quantity} | ref {reference:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%{asText}");
        return error;
    }

    private void Check(string test, string quantity, double reference, double reacao, double tolerance, double? advance = null)
    {
        var error = Report(test, quantity, reference, reacao, advance);
        Assert.True(Math.Abs(error) <= tolerance, $"{test}, {quantity}: referência {reference}, obtido {reacao} ({error:P2}).");
    }

    /// <summary>Viga reta no plano XZ dividida em <paramref name="n"/> barras iguais; devolve os nós.</summary>
    private static Node[] PlaneBeam(StructuralModel model, double length, int n, Section section, Material material, int firstNode = 1, int firstMember = 1)
    {
        var nodes = new Node[n + 1];
        for (var i = 0; i <= n; i++)
        {
            nodes[i] = model.AddPlaneNode(firstNode + i, length * i / n, 0);
            if (i > 0)
            {
                model.AddMember(new Member(firstMember + i - 1, nodes[i - 1], nodes[i], section, material));
            }
        }

        return nodes;
    }

    /// <summary>
    /// Teste 01-0015SSLLB (guia, p. 47): viga biengastada de 4 m em quatro barras de 1 m (S = 0,01 m², I = 10⁻⁴ m⁴,
    /// E = 2,1·10¹¹ Pa) com mola k = EI/l no meio e P = −10 kN no meio. Referência (rigidez direta):
    /// v₃ = −P/((24/l³ + 1/l)·EI) = −0,11905·10⁻³ m. AS 2.1: −0,119·10⁻³.
    /// </summary>
    [Fact]
    public void G0015_viga_biengastada_com_mola_no_meio()
    {
        var mat = Iso(2.1e11, 0.3);
        var model = StructuralModel.Plane();
        var nodes = PlaneBeam(model, 4, 4, Section.Plane("S", 0.01, 1e-4), mat);
        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[4]));
        model.AddSupport(Spring(nodes[2], uz: 2.1e11 * 1e-4 / 1));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[2], Fz: -1e4)));
        Check("01-0015", "v3 (mm)", -0.11905, r.Displacement(nodes[2].Id).Uz * 1000, 1e-4, -0.119);
    }

    /// <summary>
    /// Teste 01-0016SDLLB (guia, p. 51 a 53): viga biengastada de 16 m em oito barras, S = 0,06 m², I = 10⁻⁴ m⁴,
    /// E = 2,1·10¹¹ Pa, ρ = 7850 kg/m³, P = −50 kN no meio. Referências: flecha P·L³/(192EI) = 0,05079 m; frequências
    /// de viga biengastada 2,937; 8,095; 15,870; 26,228 Hz (λ = 4,730; 7,853; 10,996; 14,137). AS 2.1: 2,94; 8,09;
    /// 15,79; 25,76.
    /// </summary>
    [Fact]
    public void G0016_viga_biengastada_flecha_e_frequencias()
    {
        var mat = Iso(2.1e11, 0.3, 7850);
        var model = StructuralModel.Plane();
        var nodes = PlaneBeam(model, 16, 8, Section.Plane("S", 0.06, 1e-4), mat);
        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[8]));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[4], Fz: -5e4)));
        Check("01-0016", "flecha no meio (m)", -0.05079, r.Displacement(nodes[4].Id).Uz, 1e-3, -0.05079);
        var modal = ModalAnalysis.Run(model, 4);
        double[] reference = { 2.937, 8.095, 15.870, 26.228 }, advance = { 2.94, 8.09, 15.79, 25.76 };
        for (var i = 0; i < 4; i++)
        {
            Check("01-0016", $"modo {i + 1} (Hz)", reference[i], modal.Modes[i].Frequency, 0.02, advance[i]);
        }
    }

    /// <summary>
    /// Teste 01-0021SFLLB (guia, p. 74): pilar em balanço de 10 m em quatro barras (S = 0,01 m², I = 2·10⁻⁴ m⁴,
    /// E = 2·10¹⁰ Pa) com P = −100 kN na ponta. Referência de Euler: P_cr = π²EI/(4L²) = 98 696 N, fator 0,98696.
    /// AS 2.1: 98 699 N.
    /// </summary>
    [Fact]
    public void G0021_flambagem_de_Euler_do_balanco()
    {
        var model = StructuralModel.Plane();
        var nodes = PlaneBeam(model, 10, 4, Section.Plane("S", 0.01, 2e-4), Iso(2e10, 0.1));
        model.AddSupport(Support.Fixed(nodes[0]));
        var b = BucklingAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[4], Fx: -1e5)));
        Check("01-0021", "carga crítica (N)", 98696, b.Modes[0].Factor * 1e5, 0.005, 98699.278);
    }

    /// <summary>
    /// Teste 01-0041SSLLB (guia, p. 133): viga biapoiada de 300 cm, perfil soldado (Iz = 5462 cm⁴, área de
    /// cisalhamento 16,43 cm²), E = 2 285 938 daN/cm², G = 879 207 daN/cm², P = −20 246 daN no meio. Referência de
    /// Timoshenko: v = P·l³/(48EI) + P·l/(4·G·Av) = −0,912 − 0,105 = −1,017 cm. AS 2.1: −1,017.
    /// </summary>
    [Fact]
    public void G0041_viga_biapoiada_com_deformacao_por_cortante()
    {
        var model = StructuralModel.Plane();
        var nodes = PlaneBeam(model, 300, 10, Section.Plane("PRS", 74.95, 5462, 16.43), new Material("aço", 2285938, 0, 879207));
        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.RollerZ(nodes[10]));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[5], Fz: -20246)));
        Check("01-0041", "flecha no meio (cm)", -1.017, r.Displacement(nodes[5].Id).Uz, 0.002, -1.017);
    }

    /// <summary>Pórtico simétrico de duas águas dos testes 01-0077 e 01-0078: vão 20 m, pilares de 7,5 m, cumeeira a 10 m.</summary>
    private static (StructuralModel Model, Member[] Members, Node[] Nodes) GableFrame()
    {
        // Rigidez axial muito alta: as fórmulas de Kleinlogel desprezam o encurtamento das barras.
        var section = Section.Plane("perfil", 1e3, 1e-4);
        var mat = new Material("aço", 2.1e10);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 7.5);
        var c = model.AddPlaneNode(3, 10, 10);
        var d = model.AddPlaneNode(4, 20, 7.5);
        var e = model.AddPlaneNode(5, 20, 0);
        var members = new[]
        {
            model.AddMember(new Member(1, a, b, section, mat)),
            model.AddMember(new Member(2, b, c, section, mat)),
            model.AddMember(new Member(3, c, d, section, mat)),
            model.AddMember(new Member(4, d, e, section, mat)),
        };
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(e));
        return (model, members, new[] { a, b, c, d, e });
    }

    /// <summary>
    /// Teste 01-0077SSLPB (guia, p. 263): pórtico de duas águas rotulado nos pés (vão 20 m, pilares de 7,5 m,
    /// cumeeira a 10 m, mesma inércia em tudo) com q = 100 daN/m nas águas. Referência (Kleinlogel, carga vertical por
    /// metro de projeção horizontal): V = qL/2 = 1000; H = qL²/32·(8h + 5f)/(h²(k + 3) + f(3h + f)) = 332,9;
    /// M_B = −H·h = −2496,8; M_C = qL²/8 − H(h + f) = 1671 daN·m. AS 2.1: 1000; 332,67; −2494,99; 1673,35.
    /// O guia diz carga "perpendicular às águas", mas a fórmula e o valor de V são os da carga vertical na projeção
    /// horizontal; com a carga de fato perpendicular às águas, H e os momentos mudam (a saída mostra os dois).
    /// </summary>
    [Fact]
    public void G0077_portico_de_duas_aguas_com_carga_nas_aguas()
    {
        var (model, members, _) = GableFrame();
        var lc = new LoadCase("q");
        lc.Add(new MemberUniformLoad(members[1], LoadDirection.GlobalZ, -100, Projected: true));
        lc.Add(new MemberUniformLoad(members[2], LoadDirection.GlobalZ, -100, Projected: true));
        var r = LinearStaticAnalysis.Run(model, lc);
        Check("01-0077", "V_A (daN)", 1000, r.Reaction(1).Fz, 1e-6, 1000);
        Check("01-0077", "H_A (daN)", 332.9, Math.Abs(r.Reaction(1).Fx), 0.002, 332.67);
        Check("01-0077", "|M_B| (daN·m)", 2496.8, Math.Abs(r.InternalForcesAt(1, 7.5).My), 0.002, 2494.99);
        Check("01-0077", "|M_C| (daN·m)", 1671, Math.Abs(r.InternalForcesAt(2, members[1].Length).My), 0.002, 1673.35);

        var normal = new LoadCase("q normal às águas");
        normal.Add(new MemberUniformLoad(members[1], LoadDirection.LocalZ, -100));
        normal.Add(new MemberUniformLoad(members[2], LoadDirection.LocalZ, -100));
        var rn = LinearStaticAnalysis.Run(model, normal);
        _out.WriteLine($"01-0077 com a carga normal às águas: V_A = {rn.Reaction(1).Fz:F1}, H_A = {rn.Reaction(1).Fx:F1}, M_C = {rn.InternalForcesAt(2, members[1].Length).My:F1}");
    }

    /// <summary>
    /// Teste 01-0078SSLPB (guia, p. 265): o mesmo pórtico com q = 100 daN/m horizontal no pilar da esquerda.
    /// Referência (Kleinlogel): V_A = −V_E = −q·h²/(2L) = −140,6; H_E = q·h²/16·(5kh + 6(2h + f))/(h²(k + 3) + f(3h + f))
    /// = 170,9; H_A = H_E − q·h = −579,1; M_B = q·h²/2 − H_E·h = 1530,8; M_C = q·h²/4 − H_E(h + f) = −302,7;
    /// M_D = −H_E·h = −1281,7 daN·m. AS 2.1: −140,63; 579,17; 170,83; 1531,26; −302,06; −1281,23.
    /// </summary>
    [Fact]
    public void G0078_portico_de_duas_aguas_com_vento_no_pilar()
    {
        var (model, members, _) = GableFrame();
        var r = LinearStaticAnalysis.Run(model, new LoadCase("q").Add(new MemberUniformLoad(members[0], LoadDirection.GlobalX, 100)));
        Check("01-0078", "|V_A| (daN)", 140.6, Math.Abs(r.Reaction(1).Fz), 0.002, 140.63);
        Check("01-0078", "|H_A| (daN)", 579.1, Math.Abs(r.Reaction(1).Fx), 0.002, 579.17);
        Check("01-0078", "|H_E| (daN)", 170.9, Math.Abs(r.Reaction(5).Fx), 0.002, 170.83);
        Check("01-0078", "|M_B| (daN·m)", 1530.8, Math.Abs(r.InternalForcesAt(1, 7.5).My), 0.002, 1531.26);
        Check("01-0078", "|M_C| (daN·m)", 302.7, Math.Abs(r.InternalForcesAt(2, members[1].Length).My), 0.005, 302.06);
        Check("01-0078", "|M_D| (daN·m)", 1281.7, Math.Abs(r.InternalForcesAt(4, 0).My), 0.002, 1281.23);
        // Os sinais do guia: M_B e M_D de sentidos opostos.
        Assert.True(r.InternalForcesAt(1, 7.5).My * r.InternalForcesAt(4, 0).My < 0);
    }

    /// <summary>
    /// Teste 01-0091HFLLB (guia, p. 286): IPE 200 biengastado de 10 m (A = 28,5 cm², Iy = 142 cm⁴ no eixo fraco,
    /// Iz = 1943 cm⁴, E = 2,1·10¹¹ Pa, α = 10⁻⁵/°C) aquecido de 5 °C, mais 1 N no meio para iniciar a deformada.
    /// Referência: N = −E·A·α·ΔT = −29,925 kN; carga crítica π²EI/(L/2)² = 117,724 kN (fator 3,934).
    /// AS 2.1: −29,90 e −118,08 kN.
    /// </summary>
    [Fact]
    public void G0091_flambagem_termica_de_viga_biengastada()
    {
        var mat = new Material("aço", 2.1e11, 0, 2.1e11 / 2.6, 1e-5);
        var section = new Section("IPE 200", 2.85e-3, 1.943e-5, 1.42e-6, 6.46e-8);
        var model = new StructuralModel();
        var nodes = new Node[11];
        var lc = new LoadCase("ΔT");
        for (var i = 0; i <= 10; i++)
        {
            nodes[i] = model.AddNode(i + 1, i, 0, 0);
            if (i > 0)
            {
                lc.Add(new MemberTemperatureLoad(model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, mat)), 5));
            }
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[10]));
        lc.Add(new NodalLoad(nodes[5], Fz: 1));
        var r = LinearStaticAnalysis.Run(model, lc);
        Check("01-0091", "N (kN)", -29.925, r.InternalForcesAt(3, 0.5).N / 1000, 1e-6, -29.90);
        var b = BucklingAnalysis.Run(model, lc);
        Check("01-0091", "N crítico (kN)", -117.724, -b.Modes[0].Factor * 29.925, 0.01, -118.08);
    }

    /// <summary>
    /// Teste 01-0092HFLLB (guia, p. 289): o balanço do 01-0021 resfriado de 50 °C (α = 10⁻⁵/°C), com P = −100 kN na
    /// ponta. Referência: encurtamento P·L/(ES) + α·ΔT·L = −0,5 − 0,5 = −1,0 cm; N = −100 kN (a temperatura não gera
    /// esforço no balanço) e carga crítica 98 696 N. AS 2.1: −1,0 cm; −100 000; −98 696.
    /// </summary>
    [Fact]
    public void G0092_flambagem_do_balanco_com_temperatura()
    {
        var model = StructuralModel.Plane();
        var mat = new Material("concreto", 2e10, 0, 0, 1e-5);
        var nodes = PlaneBeam(model, 10, 4, Section.Plane("S", 0.01, 2e-4), mat);
        model.AddSupport(Support.Fixed(nodes[0]));
        var lc = new LoadCase("P e ΔT").Add(new NodalLoad(nodes[4], Fx: -1e5));
        foreach (var m in model.Members)
        {
            lc.Add(new MemberTemperatureLoad(m, -50));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Check("01-0092", "u na ponta (cm)", -1.0, r.Displacement(nodes[4].Id).Ux * 100, 1e-6, -1.0);
        Check("01-0092", "N (N)", -1e5, r.InternalForcesAt(1, 0).N, 1e-9, -1e5);
        Check("01-0092", "N crítico (N)", 98696, BucklingAnalysis.Run(model, lc).Modes[0].Factor * 1e5, 0.005, 98696);
    }

    /// <summary>
    /// Teste 01-0094SSLLB (guia, p. 291 a 296): quatro barras (S = 0,02 m², E = 2,1·10⁸ N/m²) dos cantos de um quadrado
    /// de 3 m de lado até um nó 3 m acima do centro, que tem mola vertical K = 50 000 kN/m; P = −100 kN nesse nó.
    /// Referência (rigidez direta): v₅ = −P/(4·ES·H²/L³ + K) = −1,885·10⁻³ m; N = −1759 N em cada barra; reações
    /// verticais de 1436 N nos cantos, horizontais de 1015/√2 = 718 N e 94 253 N na mola.
    /// AS 2.1: −1,885·10⁻³; −1759; −1436,55; 718,27; 94 253,81.
    /// </summary>
    [Fact]
    public void G0094_barras_espaciais_com_apoio_elastico()
    {
        var mat = new Material("barra", 2.1e8);
        var section = new Section("S", 0.02, 1, 1, 1);
        var model = new StructuralModel();
        var top = model.AddNode(5, 0, 0, 3);
        model.AddSupport(new Support(top, new[] { false, false, false, true, true, true }, new[] { 0, 0, 5e7, 0, 0, 0 }));
        var corners = new[] { (1.5, 1.5), (-1.5, 1.5), (-1.5, -1.5), (1.5, -1.5) };
        for (var i = 0; i < 4; i++)
        {
            var c = model.AddNode(i + 1, corners[i].Item1, corners[i].Item2, 0);
            model.AddSupport(Support.Fixed(c));
            model.AddMember(new Member(i + 1, c, top, section, mat, MemberBehavior.Truss));
        }

        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(top, Fz: -1e5)));
        Check("01-0094", "v5 (mm)", -1.885, r.Displacement(5).Uz * 1000, 0.001, -1.885);
        Check("01-0094", "N (N)", -1759, r.InternalForcesAt(1, 1).N, 0.001, -1759);
        Check("01-0094", "reação vertical do canto (N)", 1436, r.Reaction(1).Fz, 0.001, 1436.55);
        Check("01-0094", "reação horizontal do canto (N)", 718, Math.Abs(r.Reaction(1).Fx), 0.002, 718.27);
        Check("01-0094", "reação da mola (N)", 94253, r.Reaction(5).Fz, 1e-4, 94253.81);
    }

    /// <summary>
    /// Viga dos testes 01-0100 a 01-0102: tramo de 10 m apoiado nos nós 1 e 2, balanço de 10 m até o nó 3 com batente
    /// que só impede a subida, Iz = 1943 cm⁴ (IPE 200), E = 2,1·10¹¹ Pa, P = −100 N no meio do tramo.
    /// </summary>
    private (NonlinearLinkStep Step, Node[] Nodes) BeamWithStop(double stiffness)
    {
        var model = StructuralModel.Plane();
        var nodes = PlaneBeam(model, 20, 2, Section.Plane("IPE 200", 2.85e-3, 1.943e-5), new Material("aço", 2.1e11));
        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.RollerZ(nodes[1]));
        var lc = new LoadCase("P").Add(new MemberPointLoad(model.GetMember(1), LoadDirection.GlobalZ, -100, 5));
        var links = stiffness > 0
            ? new[] { new NonlinearLink(nodes[2], null, V(0, 0, -1), LinkLaw.Gap(stiffness)) }
            : Array.Empty<NonlinearLink>();
        return (NonlinearLinkAnalysis.RunStatic(model, lc, links, steps: 2)[^1], nodes);
    }

    /// <summary>
    /// Testes 01-0100SSNLB, 01-0101SSNLB e 01-0102SSNLB (guia, p. 309 a 317): a viga com batente de rigidez 0, infinita
    /// (10³⁰ N/m no guia; aqui 10¹⁵) e 10 000 N/m. O balanço quer subir, então o batente trabalha. Referências do guia
    /// (fórmulas fechadas; rotações positivas no sentido anti-horário, β = −Ry deste modelo):
    /// k = 0 — β₁ = −1,53·10⁻⁴; β₂ = 1,53·10⁻⁴; v₃ = 1,53·10⁻³ m; β₃ = 1,53·10⁻⁴; M₂ = 0; M no meio do tramo 250 N·m;
    /// k → ∞ — β₁ = −1,15·10⁻⁴; β₂ = 0,77·10⁻⁴; v₃ = 0; β₃ = −0,38·10⁻⁴; M₂ = 93,75; M no meio 203,13;
    /// k = 10⁴ — β₁ = −1,29·10⁻⁴; β₂ = 1,06·10⁻⁴; v₃ = 0,58·10⁻³; β₃ = 0,34·10⁻⁴; M₂ = 58,15; M no meio 220,9.
    /// Os momentos vão em valor absoluto (o guia dá −93,75 e −58,15 no apoio e −203,13 e −220,9 no vão).
    /// AS 2.1: os mesmos valores, com M₂ = 93,649 e 58,117.
    /// </summary>
    [Theory]
    [InlineData("01-0100", 0, -1.53e-4, 1.53e-4, 1.53e-3, 1.53e-4, 0, 250)]
    [InlineData("01-0101", 1e15, -1.15e-4, 0.77e-4, 0, -0.38e-4, 93.75, 203.13)]
    [InlineData("01-0102", 1e4, -1.29e-4, 1.06e-4, 0.58e-3, 0.34e-4, 58.15, 220.9)]
    public void G0100_a_0102_viga_com_batente(string test, double k, double b1, double b2, double v3, double b3, double m2, double mid)
    {
        var (step, nodes) = BeamWithStop(k);
        var s = step.State;
        // O guia dá as rotações com dois ou três algarismos: tolerância de meia unidade do último algarismo.
        Check(test, "β1 (rad)", b1, -s.Displacement(nodes[0].Id).Ry, 0.01);
        Check(test, "β2 (rad)", b2, -s.Displacement(nodes[1].Id).Ry, 0.01);
        if (v3 == 0)
        {
            Report(test, "v3 (m)", v3, s.Displacement(nodes[2].Id).Uz);
            Assert.True(Math.Abs(s.Displacement(nodes[2].Id).Uz) < 1e-9);
        }
        else
        {
            Check(test, "v3 (m)", v3, s.Displacement(nodes[2].Id).Uz, 0.01);
        }

        Check(test, "β3 (rad)", b3, -s.Displacement(nodes[2].Id).Ry, 0.02);
        if (m2 == 0)
        {
            Assert.True(Math.Abs(s.InternalForcesAt(1, 10).My) < 1e-9);
        }
        else
        {
            Check(test, "|M2| (N·m)", m2, Math.Abs(s.InternalForcesAt(1, 10).My), 0.001);
        }

        Check(test, "|M| no meio do tramo (N·m)", mid, Math.Abs(s.InternalForcesAt(1, 5).My), 0.001);
    }

    /// <summary>Quadro dos testes 01-0103 e 01-0104: quadrado de 5 m (nós 1 e 2 embaixo, apoiados; 3 e 4 em cima).</summary>
    private static (StructuralModel Model, Member[] Bars) Square(bool tensionOnlyDiagonals)
    {
        var mat = new Material("aço", 2.1e11);
        Section full = Section.Plane("S", 0.005, 1), half = Section.Plane("S/√2", 0.005 / Math.Sqrt(2), 1);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 5, 0);
        var n3 = model.AddPlaneNode(3, 5, 5);
        var n4 = model.AddPlaneNode(4, 0, 5);
        Member Bar(int id, Node a, Node b, Section s, bool diagonal) =>
            model.AddMember(new Member(id, a, b, s, mat, MemberBehavior.Truss) { AxialLimit = diagonal && tensionOnlyDiagonals ? AxialLimit.TensionOnly : AxialLimit.None });
        var bars = new[]
        {
            Bar(1, n1, n2, full, false), Bar(2, n2, n3, full, false), Bar(3, n4, n3, full, false), Bar(4, n1, n4, full, false),
            Bar(5, n1, n3, half, true), Bar(6, n4, n2, half, true),
        };
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        return (model, bars);
    }

    /// <summary>
    /// Teste 01-0103SSLLB (guia, p. 318): quadrado de barras de 5 m (S = 50 cm², diagonais com S/√2; o radical se perde
    /// na extração do texto, mas só S/√2 reproduz os esforços e deslocamentos de referência), E = 2,1·10¹¹ Pa,
    /// apoiado nos nós de baixo, P = 50 kN horizontal no nó 3. Referência: u₃ = 30PL/(11ES) = 0,649 mm;
    /// v₃ = −6PL/(11ES) = −0,129 mm; u₄ = 25PL/(11ES) = 0,541 mm; v₄ = 5PL/(11ES) = 0,108 mm; N₂₃ = −6P/11 = −27 272;
    /// N₄₃ = N₁₄ = 5P/11 = 22 727; N₁₃ = 6√2·P/11 = 38 569; N₄₂ = −5√2·P/11 = −32 141 N. AS 2.1: os mesmos.
    /// </summary>
    [Fact]
    public void G0103_quadro_de_barras_linear()
    {
        var (model, _) = Square(false);
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(model.GetNode(3), Fx: 5e4)));
        Check("01-0103", "u3 (m)", 30.0 / 11 * 5e4 * 5 / (2.1e11 * 0.005), r.Displacement(3).Ux, 1e-9, 0.000649);
        Check("01-0103", "v3 (m)", -6.0 / 11 * 5e4 * 5 / (2.1e11 * 0.005), r.Displacement(3).Uz, 1e-9, -0.000129);
        Check("01-0103", "u4 (m)", 25.0 / 11 * 5e4 * 5 / (2.1e11 * 0.005), r.Displacement(4).Ux, 1e-9, 0.000541);
        Check("01-0103", "v4 (m)", 5.0 / 11 * 5e4 * 5 / (2.1e11 * 0.005), r.Displacement(4).Uz, 1e-9, 0.000108);
        Check("01-0103", "N23 (N)", -27272.7, r.InternalForcesAt(2, 1).N, 1e-5, -27272);
        Check("01-0103", "N43 (N)", 22727.3, r.InternalForcesAt(3, 1).N, 1e-5, 22727);
        Check("01-0103", "N14 (N)", 22727.3, r.InternalForcesAt(4, 1).N, 1e-5, 22727);
        Check("01-0103", "N13 (N)", 38569.4, r.InternalForcesAt(5, 1).N, 1e-5, 38569);
        Check("01-0103", "N42 (N)", -32141.2, r.InternalForcesAt(6, 1).N, 1e-5, -32141);
        Assert.True(Math.Abs(r.InternalForcesAt(1, 1).N) < 1e-6);
    }

    /// <summary>
    /// Teste 01-0104SSNLB (guia, p. 321): o mesmo quadro com as diagonais só à tração. A diagonal 4–2, comprimida no
    /// caso linear, sai. Referência: N₂₃ = −P = −50 000; N₁₃ = √2·P = 70 711; as outras barras zeradas;
    /// v₃ = −PL/(ES) = −0,238 mm, v₄ = 0 e u₃ = u₄ = 5PL/(ES) = 1,1905 mm (a diagonal de área S/√2 alonga 2√2·PL/(ES)).
    /// O guia imprime "5PL/(11ES) = 0,001195 m": o 11 sobra na fórmula e o valor está arredondado para cima; o AS 2.1
    /// dá 1,190 mm, igual a 5PL/(ES).
    /// </summary>
    [Fact]
    public void G0104_quadro_com_diagonais_so_a_tracao()
    {
        var (model, _) = Square(true);
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(model.GetNode(3), Fx: 5e4)));
        const double pl = 5e4 * 5 / (2.1e11 * 0.005);
        Check("01-0104", "N23 (N)", -5e4, r.InternalForcesAt(2, 1).N, 1e-6, -5e4);
        Check("01-0104", "N13 (N)", 70710.7, r.InternalForcesAt(5, 1).N, 1e-6, 70711);
        foreach (var id in new[] { 1, 3, 4, 6 })
        {
            Assert.True(Math.Abs(r.InternalForcesAt(id, 1).N) < 1e-6);
        }

        Check("01-0104", "v3 (m)", -pl, r.Displacement(3).Uz, 1e-6, -0.000238);
        Assert.True(Math.Abs(r.Displacement(4).Uz) < 1e-12);
        Report("01-0104", "u3 (m), valor impresso no guia", 0.001195, r.Displacement(3).Ux, 0.001190);
        Check("01-0104", "u3 (m) = 5PL/(ES)", 5 * pl, r.Displacement(3).Ux, 1e-6, 0.001190);
        Check("01-0104", "u4 = u3", r.Displacement(3).Ux, r.Displacement(4).Ux, 1e-9);
    }
}
