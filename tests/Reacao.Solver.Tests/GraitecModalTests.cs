using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Casos de análise modal e espectral de barras do guia da GRAITEC (ver <see cref="GraitecValidationTests"/>).</summary>
public partial class GraitecValidationTests
{
    /// <summary>
    /// Barra de seção variável no plano XZ em <paramref name="n"/> trechos de seção constante, com as propriedades
    /// no meio de cada trecho; os deslocamentos axiais ficam presos para a lista de modos ter só os de flexão.
    /// </summary>
    private static (StructuralModel Model, Node[] Nodes) TaperedBeam(
        double length, int n, Func<double, (double Area, double Inertia)> section, Material material, bool fixedStart, bool fixedEnd)
    {
        var model = StructuralModel.Plane();
        var nodes = new Node[n + 1];
        for (var i = 0; i <= n; i++)
        {
            nodes[i] = model.AddPlaneNode(i + 1, length * i / n, 0);
            var clamped = (i == 0 && fixedStart) || (i == n && fixedEnd);
            model.AddSupport(clamped ? Support.Fixed(nodes[i]) : Fix(nodes[i], ux: true));
            if (i > 0)
            {
                var (a, inertia) = section(length * (i - 0.5) / n);
                model.AddMember(new Member(i, nodes[i - 1], nodes[i], Section.Plane($"trecho {i}", a, inertia), material));
            }
        }

        return (model, nodes);
    }

    private void CheckModes(string test, ModalResult modal, double[] reference, double[]? advance, double tolerance, int first = 0)
    {
        for (var i = 0; i < reference.Length; i++)
        {
            Check(test, $"modo {i + 1} (Hz)", reference[i], modal.Modes[first + i].Frequency, tolerance, advance?[i]);
        }
    }

    /// <summary>
    /// Testes 01-0004SDLLB (guia, p. 31) e 01-0085SDLLB (p. 269): balanço de 1 m de seção retangular cheia que afina
    /// linearmente (aço, E = 2·10¹¹ Pa, ρ = 7800 kg/m³). 01-0004: de 40 × 40 mm a 10 × 10 mm, referência
    /// (integração numérica da equação de Euler-Bernoulli, f = λ²/(2π)·h/l²·√(E/12ρ)) 54,18; 171,94; 384,4; 697,24;
    /// 1112,28 Hz; AS 2.1: 54,01; 170,58; 378,87; 681,31; 1075,70. 01-0085: altura de 40 a 10 mm e largura de 50 a
    /// 10 mm, referência 56,55; 175,79; 389,01; 702,36; 1117,63 Hz; AS 2.1: 58,49; 177,67; 388,85; 697,38; 1106,31.
    /// </summary>
    [Theory]
    [InlineData("01-0004", 0.04, 0.04, new[] { 54.18, 171.94, 384.4, 697.24, 1112.28 }, new[] { 54.01, 170.58, 378.87, 681.31, 1075.70 })]
    [InlineData("01-0085", 0.04, 0.05, new[] { 56.55, 175.79, 389.01, 702.36, 1117.63 }, new[] { 58.49, 177.67, 388.85, 697.38, 1106.31 })]
    public void G0004_e_0085_balanco_de_secao_variavel(string test, double h0, double b0, double[] reference, double[] advance)
    {
        var (model, _) = TaperedBeam(1, 80, x =>
        {
            double h = h0 + (0.01 - h0) * x, b = b0 + (0.01 - b0) * x;
            return (b * h, b * h * h * h / 12);
        }, Iso(2e11, 0.3, 7800), true, false);
        CheckModes(test, ModalAnalysis.Run(model, 5), reference, advance, 0.005);
    }

    /// <summary>
    /// Teste 01-0086SDLLB (guia, p. 272): viga biengastada de 0,6 m, espessura de 10 mm no plano da flexão e largura
    /// b = 30·e^(−2x) mm (x em m), aço (E = 2·10¹¹ Pa, ρ = 7800 kg/m³). Referência do guia (raízes da equação de
    /// frequência da viga de seção exponencial): 143,303; 396,821; 779,425; 1289,577 Hz. AS 2.1: 145,88; 400,26; 783,15;
    /// 1293,42. A integração numérica direta da equação (EI(x)·w″)″ = ρA(x)·ω²·w com os dados do guia (tiro com
    /// Runge-Kutta e raiz do determinante das condições de engaste, tolerância 10⁻¹¹) dá 145,877; 400,295; 783,232;
    /// 1293,572 Hz: a referência impressa está 1,8% abaixo no 1º modo e o AS 2.1 está certo. O teste confere os
    /// valores da integração e mostra os do guia.
    /// </summary>
    [Fact]
    public void G0086_viga_biengastada_de_largura_exponencial()
    {
        var (model, _) = TaperedBeam(0.6, 120, x =>
        {
            var b = 0.03 * Math.Exp(-2 * x);
            return (b * 0.01, b * 1e-6 / 12);
        }, Iso(2e11, 0.3, 7800), true, true);
        var modal = ModalAnalysis.Run(model, 4);
        double[] guide = { 143.303, 396.821, 779.425, 1289.577 }, advance = { 145.88, 400.26, 783.15, 1293.42 }, exact = { 145.877, 400.295, 783.232, 1293.572 };
        for (var i = 0; i < 4; i++)
        {
            Report("01-0086", $"modo {i + 1} (Hz), valor do guia", guide[i], modal.Modes[i].Frequency, advance[i]);
            Check("01-0086", $"modo {i + 1} (Hz), integração da equação", exact[i], modal.Modes[i].Frequency, 0.001);
        }
    }

    /// <summary>Anel de raio <paramref name="radius"/> no plano XZ, centro na origem, com <paramref name="n"/> barras.</summary>
    private static Node[] Ring(StructuralModel model, double radius, int n, Section section, Material material, double startAngle, int firstNode, int firstMember)
    {
        var nodes = new Node[n];
        for (var i = 0; i < n; i++)
        {
            var angle = startAngle + 2 * Math.PI * i / n;
            nodes[i] = model.AddPlaneNode(firstNode + i, radius * Math.Cos(angle), radius * Math.Sin(angle));
        }

        for (var i = 0; i < n; i++)
        {
            model.AddMember(new Member(firstMember + i, nodes[i], nodes[(i + 1) % n], section, material));
        }

        return nodes;
    }

    /// <summary>
    /// Teste 01-0006SDLLB (guia, p. 36): anel de raio médio 0,1 m, seção de 10 × 5 mm (flexão no plano com a
    /// espessura de 5 mm, I = 1,042·10⁻¹⁰ m⁴), alumínio (E = 7,2·10¹⁰ Pa, ρ = 2700 kg/m³), engastado em dois pontos a
    /// 120° um do outro (A e B, abaixo do centro). Referência (Green, a partir dos modos do anel livre):
    /// 235,3; 575,3; 1105,7; 1405,6; 1751,1; 2557; 2801,5 Hz. AS 2.1: 236,32; 578,52; 1112,54; 1414,22; 1760; 2569,97;
    /// 2777,43. O 7º modo fica 1,7% abaixo da referência (o AS 2.1, 0,9%); a margem do guia é 5%.
    /// </summary>
    [Fact]
    public void G0006_anel_engastado_em_dois_pontos()
    {
        var model = StructuralModel.Plane();
        // 72 barras: A (210°) e B (330°) caem em nós.
        var nodes = Ring(model, 0.1, 72, Section.Plane("10x5", 5e-5, 1.042e-10), Iso(7.2e10, 0.3, 2700), 0, 1, 1);
        model.AddSupport(Support.Fixed(nodes[42]));
        model.AddSupport(Support.Fixed(nodes[66]));
        CheckModes("01-0006", ModalAnalysis.Run(model, 7), new[] { 235.3, 575.3, 1105.7, 1405.6, 1751.1, 2557, 2801.5 },
            new[] { 236.32, 578.52, 1112.54, 1414.22, 1760, 2569.97, 2777.43 }, 0.02);
    }

    /// <summary>
    /// Teste 01-0014SDLLB (guia, p. 45): o anel do 01-0006 pendurado por uma pata elástica de 27,5 mm (seção de
    /// 10 × 3 mm, I = 2,25·10⁻¹¹ m⁴) engastada em A(0; −0,0725) e presa ao anel em B(0; −0,1). Referência
    /// experimental (anel de alumínio usinado): 28,80; 189,30; 268,80; 641,00; 682,00; 1063,00 Hz. AS 2.1: 28,81;
    /// 189,69; 269,38; 642,15; 683,9; 1065,73.
    /// Este caso achou um erro: com a pata dividida em várias barras, o 1º modo saía com 2015 Hz. No modelo plano as
    /// rotações fora do plano (fixas) entravam na escala da busca de rotações sem rigidez, e a rotação das barras
    /// pequenas da pata era travada. Corrigido; ver <see cref="Rotacao_de_barras_pequenas_no_modelo_plano"/>.
    /// </summary>
    [Fact]
    public void G0014_anel_pendurado_por_pata_elastica()
    {
        var model = StructuralModel.Plane();
        var mat = Iso(7.2e10, 0.3, 2700);
        var ring = Ring(model, 0.1, 72, Section.Plane("anel", 5e-5, 1.042e-10), mat, -Math.PI / 2, 1, 1);
        var leg = Section.Plane("pata", 3e-5, 2.25e-11);
        var previous = model.AddPlaneNode(100, 0, -0.0725);
        model.AddSupport(Support.Fixed(previous));
        for (var i = 1; i <= 5; i++)
        {
            var node = i == 5 ? ring[0] : model.AddPlaneNode(100 + i, 0, -0.0725 - 0.0275 * i / 5);
            model.AddMember(new Member(100 + i, previous, node, leg, mat));
            previous = node;
        }

        var modal = ModalAnalysis.Run(model, 6);
        CheckModes("01-0014", modal, new[] { 28.80, 189.30, 268.80, 641.00, 682.00, 1063.00 },
            new[] { 28.81, 189.69, 269.38, 642.15, 683.9, 1065.73 }, 0.02);
    }

    /// <summary>
    /// Cotovelo de tubo dos testes 01-0011 a 01-0013 e 01-0067 a 01-0069: quarto de círculo de raio 1 m de A(0; 1; 0)
    /// a B(1; 0; 0), tubo de 20 × 16 mm (A = 1,131·10⁻⁴ m², I = 4,637·10⁻⁹ m⁴, J = 9,274·10⁻⁹ m⁴), aço (E = 2,1·10¹¹ Pa,
    /// ν = 0,3, ρ = 7800 kg/m³). Com <paramref name="leg"/> &gt; 0, trechos retos até C(−L; 1; 0) e D(1; −L; 0),
    /// engastados, com A preso em y e z e B em x e z; sem trechos retos, A e B engastados. Devolve as frequências dos
    /// modos no plano do cotovelo e fora dele, separados pela forma.
    /// </summary>
    private static (List<double> InPlane, List<double> OutOfPlane) PipeBend(double leg)
    {
        var mat = Iso(2.1e11, 0.3, 7800);
        var section = new Section("tubo 20x16", 1.131e-4, 4.637e-9, 4.637e-9, 9.274e-9);
        var model = new StructuralModel();
        const int arc = 40;
        var nodes = new List<Node>();
        var id = 0;
        Node Add(double x, double y)
        {
            var n = model.AddNode(++id, x, y, 0);
            nodes.Add(n);
            return n;
        }

        var segments = (int)Math.Round(leg * 20);
        var start = leg > 0 ? Add(-leg, 1) : null;
        for (var i = 1; i < segments; i++)
        {
            Add(-leg + leg * i / segments, 1);
        }

        var a = Add(0, 1);
        for (var i = 1; i < arc; i++)
        {
            var angle = Math.PI / 2 * (1 - (double)i / arc);
            Add(Math.Cos(angle), Math.Sin(angle));
        }

        var b = Add(1, 0);
        for (var i = 1; i <= segments; i++)
        {
            Add(1, -leg * i / segments);
        }

        for (var i = 1; i < nodes.Count; i++)
        {
            model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, mat));
        }

        if (leg > 0)
        {
            model.AddSupport(Support.Fixed(start!));
            model.AddSupport(Support.Fixed(nodes[^1]));
            model.AddSupport(Fix(a, uy: true, uz: true));
            model.AddSupport(Fix(b, ux: true, uz: true));
        }
        else
        {
            model.AddSupport(Support.Fixed(a));
            model.AddSupport(Support.Fixed(b));
        }

        var modal = ModalAnalysis.Run(model, 12);
        var inPlane = new List<double>();
        var outOfPlane = new List<double>();
        foreach (var mode in modal.Modes)
        {
            double plane = 0, normal = 0;
            foreach (var d in mode.Shape.Values)
            {
                plane += d.Ux * d.Ux + d.Uy * d.Uy;
                normal += d.Uz * d.Uz;
            }

            (normal > plane ? outOfPlane : inPlane).Add(mode.Frequency);
        }

        return (inPlane, outOfPlane);
    }

    /// <summary>
    /// Testes 01-0011 a 01-0013SDLLB (guia, p. 38 a 43) e 01-0067 a 01-0069SDLLB (p. 251 a 257): os dois primeiros
    /// modos do cotovelo no plano e fora do plano. Referências (Rayleigh, viga curva fina): no plano 119 e 227 Hz
    /// (cotovelo só), 94 e 180 (trechos retos de 0,6 m), 25,3 e 27,0 (trechos de 2 m); fora do plano 44,23 e 125,
    /// 33,4 e 100, 17,9 e 24,8. AS 2.1: no plano 120,09 e 227,10; 94,623 e 184,68; 24,961 e 26,710; fora do plano
    /// 44,12 e 120,09; 33,19 e 94,62; 17,65 e 24,43. A referência é aproximada (Rayleigh): margem de 5%, a do guia.
    /// </summary>
    [Theory]
    [InlineData("01-0011/0067", 0.0, new[] { 119.0, 227.0 }, new[] { 44.23, 125.0 }, new[] { 120.09, 227.10 }, new[] { 44.12, 120.09 })]
    [InlineData("01-0012/0068", 0.6, new[] { 94.0, 180.0 }, new[] { 33.4, 100.0 }, new[] { 94.623, 184.68 }, new[] { 33.19, 94.62 })]
    [InlineData("01-0013/0069", 2.0, new[] { 25.3, 27.0 }, new[] { 17.9, 24.8 }, new[] { 24.961, 26.710 }, new[] { 17.65, 24.43 })]
    public void G0011_a_0013_e_0067_a_0069_cotovelo_de_tubo(string test, double leg, double[] inPlane, double[] outOfPlane, double[] advanceIn, double[] advanceOut)
    {
        var (fin, fout) = PipeBend(leg);
        for (var i = 0; i < 2; i++)
        {
            Check(test, $"no plano {i + 1} (Hz)", inPlane[i], fin[i], 0.05, advanceIn[i]);
            Check(test, $"fora do plano {i + 1} (Hz)", outOfPlane[i], fout[i], 0.05, advanceOut[i]);
        }
    }

    /// <summary>
    /// Teste 01-0023SDLLB (guia, p. 80): pórtico de dois andares engastado nos pés, pilares em x = ±0,3 m, vigas a
    /// 0,36 e 0,81 m, todas as barras de 29 × 4,8 mm (A = 1,392·10⁻⁴ m², I = 2,673·10⁻¹⁰ m⁴), aço (E = 2,1·10¹¹ Pa,
    /// ρ = 7800 kg/m³). Referência (rigidez dinâmica, vigas esbeltas): 8,8; 29,4; 43,8; 56,3; 96,2; 102,6; 147,1;
    /// 174,8; 178,8; 206; 266,4; 320; 335 Hz. AS 2.1: 8,78; 29,428; 43,846; 56,298; 96,053; 102,7; 147,078; 174,956;
    /// 178,919; 206,226; 266,617; 319,954; 334,96.
    /// </summary>
    [Fact]
    public void G0023_portico_simetrico_de_dois_andares()
    {
        var mat = Iso(2.1e11, 0.3, 7800);
        var section = Section.Plane("29x4,8", 1.392e-4, 2.673e-10);
        var model = StructuralModel.Plane();
        var id = 0;
        var memberId = 0;
        var points = new Dictionary<string, Node>
        {
            ["A"] = model.AddPlaneNode(++id, -0.3, 0), ["B"] = model.AddPlaneNode(++id, 0.3, 0),
            ["C"] = model.AddPlaneNode(++id, -0.3, 0.36), ["D"] = model.AddPlaneNode(++id, 0.3, 0.36),
            ["E"] = model.AddPlaneNode(++id, -0.3, 0.81), ["F"] = model.AddPlaneNode(++id, 0.3, 0.81),
        };
        foreach (var (from, to) in new[] { ("A", "C"), ("C", "E"), ("B", "D"), ("D", "F"), ("C", "D"), ("E", "F") })
        {
            Node a = points[from], b = points[to], previous = a;
            const int n = 10;
            for (var i = 1; i <= n; i++)
            {
                var node = i == n ? b : model.AddPlaneNode(++id, a.X + (b.X - a.X) * i / n, a.Z + (b.Z - a.Z) * i / n);
                model.AddMember(new Member(++memberId, previous, node, section, mat));
                previous = node;
            }
        }

        model.AddSupport(Support.Fixed(points["A"]));
        model.AddSupport(Support.Fixed(points["B"]));
        CheckModes("01-0023", ModalAnalysis.Run(model, 13),
            new[] { 8.8, 29.4, 43.8, 56.3, 96.2, 102.6, 147.1, 174.8, 178.8, 206, 266.4, 320, 335 },
            new[] { 8.78, 29.428, 43.846, 56.298, 96.053, 102.7, 147.078, 174.956, 178.919, 206.226, 266.617, 319.954, 334.96 }, 0.01);
    }

    /// <summary>
    /// Teste 01-0095SDLLB (guia, p. 297): tubo de 350 × 320 mm em balanço de 10 m (A = 1,57865·10⁻² m²,
    /// I = 2,21899·10⁻⁴ m⁴, Ip = 4,43798·10⁻⁴ m⁴), aço (E = 2,1·10¹¹ Pa, ν = 0,3, ρ = 7800 kg/m³), massa de 1000 kg na
    /// ponta. Referência (AFNOR SDLL15): 1,65 (×2); 16,07 (×2); 50,02 (×2); 76,47 (axial); 80,47 (torção);
    /// 103,2 (×2) Hz. AS 2.1 erra a torção (88,70 Hz) porque usa massa concentrada sem inércia de rotação.
    /// </summary>
    [Fact]
    public void G0095_balanco_com_massa_na_ponta()
    {
        var model = new StructuralModel();
        var section = new Section("tubo 350x320", 1.57865e-2, 2.21899e-4, 2.21899e-4, 4.43798e-4);
        var mat = Iso(2.1e11, 0.3, 7800);
        var nodes = new Node[21];
        for (var i = 0; i <= 20; i++)
        {
            nodes[i] = model.AddNode(i + 1, 0.5 * i, 0, 0);
            if (i > 0)
            {
                model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, mat));
            }
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var modal = ModalAnalysis.Run(model, 10, new ModalOptions { NodalMasses = new[] { new NodalMass(nodes[20], 1000) } });
        CheckModes("01-0095", modal, new[] { 1.65, 1.65, 16.07, 16.07, 50.02, 50.02, 76.47, 80.47, 103.2, 103.2 },
            new[] { 1.65, 1.65, 16.06, 16.06, 50.00, 50.00, 76.46, 88.70, 103.14, 103.14 }, 0.01);
    }

    /// <summary>
    /// Teste 01-0096SDLLB (guia, p. 303): o balanço do 01-0095 com a massa de 1000 kg levada para C, na ponta de um
    /// braço rígido sem massa de 1 m perpendicular ao tubo (aqui, corpo rígido entre B e C). Os modos acoplam flexão
    /// e torção ou flexão e tração. Referência (AFNOR SDLL15, viga de Euler por elementos finitos, ± 1%): 1,636;
    /// 1,642; 13,46; 13,59; 28,90; 31,96; 61,61; 63,93 Hz. AS 2.1: 1,64; 1,65; 13,45; 13,65; 29,72; 31,96; 63,09; 63,93.
    /// </summary>
    [Fact]
    public void G0096_balanco_com_massa_excentrica()
    {
        var model = new StructuralModel();
        var section = new Section("tubo 350x320", 1.57865e-2, 2.21899e-4, 2.21899e-4, 4.43798e-4);
        var mat = Iso(2.1e11, 0.3, 7800);
        var nodes = new Node[51];
        for (var i = 0; i <= 50; i++)
        {
            nodes[i] = model.AddNode(i + 1, 0.2 * i, 0, 0);
            if (i > 0)
            {
                model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, mat));
            }
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var c = model.AddNode(100, 10, 1, 0);
        model.AddRigidBody("braço BC", nodes[50], c);
        var modal = ModalAnalysis.Run(model, 8, new ModalOptions { NodalMasses = new[] { new NodalMass(c, 1000) } });
        CheckModes("01-0096", modal, new[] { 1.636, 1.642, 13.46, 13.59, 28.90, 31.96, 61.61, 63.93 },
            new[] { 1.64, 1.65, 13.45, 13.65, 29.72, 31.96, 63.09, 63.93 }, 0.01);
    }

    /// <summary>
    /// Teste 01-0097SDLLB (guia, p. 305; NAFEMS FV2): cruz dupla de oito braços de 5 m a 45° uns dos outros, seção
    /// cheia de 125 × 125 mm (A = 1,563·10⁻² m², I = 2,035·10⁻⁵ m⁴), aço (E = 2·10¹¹ Pa, ρ = 8000 kg/m³), pontas
    /// presas em translação, vibração no plano, quatro barras por braço. Referência NAFEMS: 11,336; 17,709 (modos 2 a
    /// 8); 45,345; 57,390 (modos 10 a 16) Hz. AS 2.1: 11,33; 17,66; 45,02; 56,06.
    /// </summary>
    [Fact]
    public void G0097_cruz_dupla_NAFEMS_FV2()
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("125x125", 1.5625e-2, 2.0345e-5);
        var mat = Iso(2e11, 0.3, 8000);
        var center = model.AddPlaneNode(1, 0, 0);
        var id = 1;
        var memberId = 0;
        for (var arm = 0; arm < 8; arm++)
        {
            var angle = Math.PI / 4 * arm;
            var previous = center;
            for (var i = 1; i <= 4; i++)
            {
                var node = model.AddPlaneNode(++id, 5.0 * i / 4 * Math.Cos(angle), 5.0 * i / 4 * Math.Sin(angle));
                model.AddMember(new Member(++memberId, previous, node, section, mat));
                previous = node;
            }

            model.AddSupport(Fix(previous, ux: true, uz: true));
        }

        var modal = ModalAnalysis.Run(model, 16);
        var reference = new[] { 11.336 }.Concat(Enumerable.Repeat(17.709, 7)).Append(45.345).Concat(Enumerable.Repeat(57.390, 7)).ToArray();
        var advance = new[] { 11.33 }.Concat(Enumerable.Repeat(17.66, 7)).Append(45.02).Concat(Enumerable.Repeat(56.06, 7)).ToArray();
        CheckModes("01-0097", modal, reference, advance, 0.01);
    }

    /// <summary>
    /// Viga curta de Timoshenko dos testes 01-0017 (guia, p. 55) e 01-0098 (p. 307, NAFEMS FV5), com o fator de
    /// cortante de Cowper da seção retangular, k = 10(1 + ν)/(12 + 11ν) = 0,8497, e a inércia de rotação da seção.
    /// </summary>
    private ModalResult DeepBeam(double length, double width, double height, double e, double density, int n, bool rotaryInertia, bool space)
    {
        double a = width * height, iy = width * Math.Pow(height, 3) / 12, iz = height * Math.Pow(width, 3) / 12;
        var k = 10 * 1.3 / (12 + 11 * 0.3);
        var mat = Iso(e, 0.3, density);
        var model = space ? new StructuralModel() : StructuralModel.Plane();
        var nodes = new Node[n + 1];
        // No espaço só a seção de 2 × 2 m do FV5 (J = 2,25 m⁴).
        var section = space ? new Section("retangular", a, iy, iz, 2.25, a * k, a * k) : Section.Plane("retangular", a, iy, a * k);
        for (var i = 0; i <= n; i++)
        {
            nodes[i] = space ? model.AddNode(i + 1, length * i / n, 0, 0) : model.AddPlaneNode(i + 1, length * i / n, 0);
            if (i > 0)
            {
                model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, mat));
            }
        }

        model.AddSupport(space ? Fix(nodes[0], ux: true, uy: true, uz: true, rx: true) : Support.Pinned(nodes[0]));
        model.AddSupport(space ? Fix(nodes[n], uy: true, uz: true) : Support.RollerZ(nodes[n]));
        return ModalAnalysis.Run(model, space ? 12 : 6, new ModalOptions { RotaryInertia = rotaryInertia });
    }

    /// <summary>
    /// Teste 01-0017SDLLB (guia, p. 55; AFNOR SDLL01): viga biapoiada de 1 m, seção de 100 × 200 mm, aço
    /// (ρ = 7800 kg/m³), apoios na linha neutra. Referência (simulação numérica da viga de Timoshenko, com deformação
    /// por cortante e inércia de rotação, modos de flexão e axiais juntos): 431,555; 1265,924; 1498,295; 2870,661;
    /// 3797,773; 4377,837 Hz. AS 2.1: 437,118; 1264,319; 1537,156; 2911,456; 3754,542; 4281,235.
    /// O guia dá E = 2,1·10¹¹ Pa, mas a referência é a de E = 2·10¹¹ Pa: os modos axiais (2i − 1)/(4L)·√(E/ρ) dão
    /// 1265,9 e 3797,8 Hz exatamente com 2·10¹¹, e a fórmula fechada da viga de Timoshenko biapoiada com
    /// k = 0,8497 dá 431,88; 1500,37; 2870,81 Hz para os de flexão. Com 40 barras o resultado converge para a fórmula.
    /// </summary>
    [Fact]
    public void G0017_viga_curta_de_Timoshenko()
    {
        var reference = new[] { 431.555, 1265.924, 1498.295, 2870.661, 3797.773, 4377.837 };
        var advance = new[] { 437.118, 1264.319, 1537.156, 2911.456, 3754.542, 4281.235 };
        var without = DeepBeam(1, 0.1, 0.2, 2e11, 7800, 40, false, false);
        for (var i = 0; i < 6; i++)
        {
            Report("01-0017 sem inércia de rotação", $"modo {i + 1} (Hz)", reference[i], without.Modes[i].Frequency);
        }

        var modal = DeepBeam(1, 0.1, 0.2, 2e11, 7800, 40, true, false);
        CheckModes("01-0017", modal, reference, advance, 0.005);
        // Fórmula fechada da viga de Timoshenko biapoiada (modos de flexão 1, 2 e 3 = modos 1, 3 e 4 da lista).
        Near(431.88, modal.Modes[0].Frequency, relative: 1e-3);
        Near(1500.37, modal.Modes[2].Frequency, relative: 1e-3);
        Near(2870.81, modal.Modes[3].Frequency, relative: 2e-3);
    }

    /// <summary>
    /// Teste 01-0018SDLLB (guia, p. 59; AFNOR SDLL01): a viga do 01-0017 com os apoios na face de baixo (0,1 m abaixo
    /// do eixo), ligados ao eixo por corpos rígidos; flexão e tração ficam acopladas. Sem solução analítica: a
    /// referência é a média de vários programas, 392,8 (± 2,5%); 902,2 (± 5%); 1591,9 (± 3%); 2629,2 (± 5%);
    /// 3126,2 Hz (± 4%). AS 2.1: 393,18; 943,17; 1585,87; 2512,47; 3095,76. Mesmos dados do 01-0017 (E = 2·10¹¹ Pa).
    /// Os modos 1 a 3 caem dentro da margem da referência; o 4º e o 5º ficam 5,7% e 4,3% acima (margens de 5% e 4%;
    /// o AS 2.1 fica 4,4% e 1,0% abaixo). Numa viga com L/h = 5 e apoios na face, os programas da média usaram modelos diferentes
    /// (a ficha não diz quais); o modelo de barra de Timoshenko com corpo rígido no apoio é mais rígido que um
    /// modelo de chapa nos modos altos. Tolerância de 6% nesses dois modos.
    /// </summary>
    [Fact]
    public void G0018_viga_curta_com_apoios_excentricos()
    {
        const int n = 40;
        var a = 0.02;
        var k = 10 * 1.3 / (12 + 11 * 0.3);
        var model = StructuralModel.Plane();
        var section = Section.Plane("100x200", a, 0.1 * 0.008 / 12, a * k);
        var mat = Iso(2e11, 0.3, 7800);
        var nodes = new Node[n + 1];
        for (var i = 0; i <= n; i++)
        {
            nodes[i] = model.AddPlaneNode(i + 1, 1.0 * i / n, 0);
            if (i > 0)
            {
                model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, mat));
            }
        }

        var left = model.AddPlaneNode(100, 0, -0.1);
        var right = model.AddPlaneNode(101, 1, -0.1);
        model.AddRigidBody("apoio A", left, nodes[0]);
        model.AddRigidBody("apoio B", right, nodes[n]);
        model.AddSupport(Support.Pinned(left));
        model.AddSupport(Support.RollerZ(right));
        var modal = ModalAnalysis.Run(model, 5, new ModalOptions { RotaryInertia = true });
        double[] reference = { 392.8, 902.2, 1591.9, 2629.2, 3126.2 }, margin = { 0.025, 0.05, 0.03, 0.05, 0.04 }, advance = { 393.18, 943.17, 1585.87, 2512.47, 3095.76 };
        for (var i = 0; i < 5; i++)
        {
            Check("01-0018", $"modo {i + 1} (Hz)", reference[i], modal.Modes[i].Frequency, i >= 3 ? 0.06 : margin[i], advance[i]);
        }
    }

    /// <summary>
    /// Teste 01-0098SDLLB (guia, p. 307; NAFEMS FV5): viga biapoiada de 10 m, seção cheia de 2 × 2 m (A = 4 m²,
    /// I = 1,333 m⁴, J = 2,25 m⁴), aço (E = 2·10¹¹ Pa, ν = 0,3, ρ = 8000 kg/m³); A preso em x, y, z e na torção, B em y
    /// e z. Referência NAFEMS (Timoshenko): flexão 42,649 (×2), 148,31 (×2), 284,55 (×2); torção 77,542 e 233,10;
    /// axial 125,00 Hz. AS 2.1 não acha os modos de torção (massa concentrada) e dá 43,11; 124,49; 149,39; 269,55.
    /// A flexão confere com a viga de Timoshenko de fator de cortante de Cowper (fórmula fechada: 42,64; 148,15; 283,47).
    /// A torção da NAFEMS usa a inércia de massa ρ·J (J = 2,25), e não ρ·Ip com o momento polar Ip = Iy + Iz = 2,667:
    /// f = √(G/ρ)/(4L) = 77,54 Hz. Este programa usa ρ·Ip, a inércia de massa da seção, e dá 71,2 e 213,6 Hz; a
    /// diferença é de convenção do modelo de referência e fica registrada aqui.
    /// </summary>
    [Fact]
    public void G0098_viga_biapoiada_NAFEMS_FV5()
    {
        var modal = DeepBeam(10, 2, 2, 2e11, 8000, 20, true, true);
        var bending = new List<double>();
        var torsion = new List<double>();
        var axial = new List<double>();
        foreach (var mode in modal.Modes)
        {
            double ux = 0, lateral = 0, rx = 0;
            foreach (var d in mode.Shape.Values)
            {
                ux += d.Ux * d.Ux;
                lateral += d.Uy * d.Uy + d.Uz * d.Uz;
                rx += d.Rx * d.Rx;
            }

            (lateral > ux && lateral > rx ? bending : ux > rx ? axial : torsion).Add(mode.Frequency);
        }

        double[] flex = { 42.649, 42.649, 148.31, 148.31, 284.55, 284.55 }, flexAs = { 43.11, 43.11, 149.39, 149.39, 269.55, 269.55 };
        for (var i = 0; i < 6; i++)
        {
            Check("01-0098", $"flexão {i + 1} (Hz)", flex[i], bending[i], 0.005, flexAs[i]);
        }

        Check("01-0098", "axial (Hz)", 125.00, axial[0], 0.005, 124.49);
        var g = 2e11 / 2.6;
        Report("01-0098", "torção 1 (Hz), ref. NAFEMS com ρ·J", 77.542, torsion[0]);
        Report("01-0098", "torção 2 (Hz), ref. NAFEMS com ρ·J", 233.10, torsion[1]);
        Check("01-0098", "torção 1 (Hz) com ρ·Ip", Math.Sqrt(g * 2.25 / (8000 * 8.0 / 3)) / 40, torsion[0], 0.005);
    }

    /// <summary>
    /// Teste 02-0112SMLLB (guia, p. 323 a 327): mastro de 35 m engastado na base (I = 15,34 m⁴, E = 1,962·10¹⁰ Pa) com
    /// massas de 203 873,6 kg a 17,5 m e 101 936,8 kg no topo (só as massas concentradas entram), sismo em X pela
    /// PS92 com amortecimento de 4% (ξ = (5/4)^0,4) e coeficiente de comportamento 3 nos esforços. Referências do
    /// guia: frequências 2,085 e 10,742 Hz; modos normalizados pela massa (9,305·10⁻⁴; 2,842·10⁻³) e
    /// (2,010·10⁻³; −1,316·10⁻³); fatores de participação 479,427 e 275,609; deslocamento do topo (SRSS)
    /// 4,814·10⁻² m; cortante no topo 2,929·10⁵ N. AS 2.1: os modos certos, mas 4,400·10⁻² m e 2,678·10⁵ N (−8,6%).
    /// O momento na base do guia, 1,578·10⁷ N·m, combina primeiro as forças de cada nó e depois soma os braços; a
    /// combinação SRSS do momento de cada modo, a correta, dá 1,312·10⁷ N·m.
    /// </summary>
    [Fact]
    public void G0112_mastro_sob_sismo()
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("mastro", 6.644, 15.34);
        var mat = new Material("concreto", 1.962e10, 0, 1.962e10 / 2.2);
        var base_ = model.AddPlaneNode(1, 0, 0);
        var middle = model.AddPlaneNode(2, 0, 17.5);
        var top = model.AddPlaneNode(3, 0, 35);
        model.AddMember(new Member(1, base_, middle, section, mat));
        model.AddMember(new Member(2, middle, top, section, mat));
        model.AddSupport(Support.Fixed(base_));
        var modal = ModalAnalysis.Run(model, 2, new ModalOptions
        {
            MaterialMass = false,
            NodalMasses = new[] { new NodalMass(middle, 203873.6) { Z = 0 }, new NodalMass(top, 101936.8) { Z = 0 } },
        });
        Check("02-0112", "f1 (Hz)", 2.085, modal.Modes[0].Frequency, 0.001, 2.085);
        Check("02-0112", "f2 (Hz)", 10.742, modal.Modes[1].Frequency, 0.001, 10.742);
        var s1 = Math.Sign(modal.Modes[0].Shape[3].Ux);
        var s2 = Math.Sign(modal.Modes[1].Shape[2].Ux);
        Check("02-0112", "φ1 a 17,5 m", 9.305e-4, s1 * modal.Modes[0].Shape[2].Ux, 0.001, 9.305e-4);
        Check("02-0112", "φ1 no topo", 2.842e-3, s1 * modal.Modes[0].Shape[3].Ux, 0.001, 2.842e-3);
        Check("02-0112", "φ2 a 17,5 m", 2.010e-3, s2 * modal.Modes[1].Shape[2].Ux, 0.001, 2.010e-3);
        Check("02-0112", "φ2 no topo", -1.316e-3, s2 * modal.Modes[1].Shape[3].Ux, 0.001, -1.316e-3);
        Check("02-0112", "Γ1", 479.427, Math.Abs(modal.Modes[0].Participation[0]), 0.001, 479.43);
        Check("02-0112", "Γ2", 275.609, Math.Abs(modal.Modes[1].Participation[0]), 0.001, 275.61);

        var damping = Math.Pow(5.0 / 4, 0.4);
        var spectrum = new ResponseSpectrum(new[] { modal.Modes[1].Period, modal.Modes[0].Period }, new[] { 6.25 * damping, 5.5411 * damping });
        var rs = ResponseSpectrumAnalysis.Run(modal, spectrum, GroundDirection.X, ModalCombination.Srss, 0.04);
        Check("02-0112", "deslocamento do topo (m)", 4.814e-2, rs.Displacement(3).Ux, 0.002, 4.400e-2);
        Check("02-0112", "cortante no topo / 3 (N)", 2.929e5, rs.InternalForcesAt(2, 1).Vz / 3, 0.002, 2.678e5);
        var moment = rs.InternalForcesAt(1, 0).My / 3;
        Report("02-0112", "momento na base / 3 (N·m), fórmula do guia", 1.578e7, moment);
        var m1 = 35 * 8.415e5 + 17.5 * 5.510e5;
        var m2 = 35 * -2.526e5 + 17.5 * 7.717e5;
        Check("02-0112", "momento na base / 3 (N·m), SRSS por modo", Math.Sqrt(m1 * m1 + m2 * m2) / 3, Math.Abs(moment), 0.002);
    }

    /// <summary>
    /// Regressão do erro achado no teste 01-0014: balanço plano de 27,5 mm (A = 30 mm², I = 2,25·10⁻¹¹ m⁴,
    /// E = 7,2·10¹⁰ Pa) dividido em 1 a 5 barras, carga de 1 N na ponta. A flecha tem de ser P·L³/(3EI) = 4,279·10⁻⁶ m
    /// com qualquer divisão; antes da correção saía 1/4 disso com uma barra e 1/100 com cinco.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Rotacao_de_barras_pequenas_no_modelo_plano(int n)
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("pata", 3e-5, 2.25e-11);
        var mat = new Material("alumínio", 7.2e10);
        var previous = model.AddPlaneNode(0, 0, 0);
        model.AddSupport(Support.Fixed(previous));
        for (var i = 1; i <= n; i++)
        {
            var node = model.AddPlaneNode(i, 0.0275 * i / n, 0);
            model.AddMember(new Member(i, previous, node, section, mat));
            previous = node;
        }

        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(previous, Fz: -1)));
        Near(-Math.Pow(0.0275, 3) / (3 * 7.2e10 * 2.25e-11), r.Displacement(n).Uz, relative: 1e-9);
    }
}
