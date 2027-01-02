using Reacao.Core.Loading;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Recursos de casca voltados ao uso em edifícios (malha automática, viga excêntrica sob a laje, tensões nas faces,
/// cargas variáveis e concentradas, base que descola, ortotropia em qualquer direção) e os exemplos de casca do
/// manual de verificação do SAP2000 cujos enunciados foram localizados (2-008, 2-009, 2-010, 2-013 e 2-017).
/// </summary>
public class ShellFeatureTests
{
    private readonly ITestOutputHelper _out;

    public ShellFeatureTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Placa quadrada em torção pura: apoiada em três cantos e com a carga P no quarto, w = c·x·y e M_xy = P/2, então a
    /// flecha do canto carregado é P·a²/(2·D·(1 − ν)) (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª
    /// ed., art. 11). O fator de torção da casca (laje nervurada) multiplica só D_xy = D·(1 − ν)/2: a flecha fica
    /// dividida por ele no quadrilátero. O triângulo (w linear) só fecha com a torção inteira, e com o cortante estabilizado
    /// (<c>TriangleShellMatrices</c>) fica até 6% mais flexível nesta malha; com fator 0,1 o cortante parasita dele pesa
    /// (limitação anotada).
    /// </summary>
    [Theory]
    [InlineData(false, 1.0)]
    [InlineData(false, 0.1)]
    [InlineData(true, 1.0)]
    public void Fator_de_torcao_divide_a_flecha_da_placa_em_torcao_pura(bool triangles, double twist)
    {
        const double a = 2, t = 0.05, e = 30e6, nu = 0.2, p = 1;
        var material = Iso(e, nu);
        var model = new StructuralModel();
        int Id(int i, int j) => 1 + i + 5 * j;
        for (var j = 0; j <= 4; j++)
            for (var i = 0; i <= 4; i++)
                model.AddNode(Id(i, j), a * i / 4, a * j / 4, 0);
        var modifiers = twist == 1 ? null : new ShellModifiers { Twist = twist };
        var id = 1;
        for (var j = 0; j < 4; j++)
            for (var i = 0; i < 4; i++)
            {
                Node N(int di, int dj) => model.GetNode(Id(i + di, j + dj));
                if (triangles)
                {
                    model.AddShell(new ShellElement(id++, N(0, 0), N(1, 0), N(1, 1), t, material) { Modifiers = modifiers });
                    model.AddShell(new ShellElement(id++, N(0, 0), N(1, 1), N(0, 1), t, material) { Modifiers = modifiers });
                }
                else
                    model.AddShell(new ShellElement(id++, N(0, 0), N(1, 0), N(1, 1), N(0, 1), t, material) { Modifiers = modifiers });
            }

        model.AddSupport(new Support(model.GetNode(Id(0, 0)), [true, true, true, false, false, true]));
        model.AddSupport(new Support(model.GetNode(Id(4, 0)), [false, true, true, false, false, false]));
        model.AddSupport(new Support(model.GetNode(Id(0, 4)), [false, false, true, false, false, false]));
        var load = model.AddLoadCase(new LoadCase("P"));
        load.Add(new NodalLoad(model.GetNode(Id(4, 4)), Fz: -p));
        var r = LinearStaticAnalysis.Run(model, load);
        var d = e * t * t * t / (12 * (1 - nu * nu));
        var exact = p * a * a / (2 * d * (1 - nu)) / twist;
        if (triangles)
            Assert.InRange(-r.Displacement(Id(4, 4)).Uz / exact, 1.0, 1.06); // cortante estabilizado: 5% mais flexível nesta malha de 4 × 4
        else
            Near(exact, -r.Displacement(Id(4, 4)).Uz, relative: 0.01);
        var mxy = Math.Abs(r.ShellAverageAtNode(Id(2, 2)).Mxy);
        if (triangles)
            Assert.InRange(mxy / (p / 2), 1.0, 1.05); // 3,8% acima com o cortante estabilizado
        else
            Near(p / 2, mxy, relative: 0.01);
    }

    /// <summary>
    /// Triângulo em placa fina engastada: placa quadrada de 5 m, t = 0,12 m, q = 10 kN/m², malha de 0,5 m com as diagonais
    /// todas no mesmo sentido (os cantos ficam com os três nós no engaste). Flecha no centro w = 0,00126·q·a⁴/D
    /// (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 44, tabela 35). Sem o cortante
    /// estabilizado o MITC3 travava: 10% abaixo e, com a opção de placa fina (cortante 1.000 vezes mais rígido), 98% abaixo.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Triangulo_nao_trava_na_placa_fina_engastada(bool thin)
    {
        const double a = 5, t = 0.12, e = 27e6, nu = 0.2, q = 10;
        const int n = 10;
        var material = Iso(e, nu);
        var model = new StructuralModel();
        int Id(int i, int j) => 1 + i + (n + 1) * j;
        for (var j = 0; j <= n; j++)
            for (var i = 0; i <= n; i++)
            {
                var node = model.AddNode(Id(i, j), a * i / n, a * j / n, 0);
                if (i == 0 || j == 0 || i == n || j == n)
                    model.AddSupport(new Support(node, [true, true, true, true, true, true]));
            }

        var lc = model.AddLoadCase(new LoadCase("q"));
        var id = 1;
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                Node N(int di, int dj) => model.GetNode(Id(i + di, j + dj));
                foreach (var s in new[] { new ShellElement(id++, N(0, 0), N(1, 0), N(1, 1), t, material) { ThinPlate = thin }, new ShellElement(id++, N(0, 0), N(1, 1), N(0, 1), t, material) { ThinPlate = thin } })
                {
                    model.AddShell(s);
                    lc.Add(new ShellPressure(s, -q, ShellLoadDirection.GlobalZ));
                }
            }

        var r = LinearStaticAnalysis.Run(model, lc);
        var d = e * t * t * t / (12 * (1 - nu * nu));
        var ratio = -r.Displacement(Id(n / 2, n / 2)).Uz / (0.00126 * q * Math.Pow(a, 4) / d);
        Assert.InRange(ratio, 0.95, 1.02); // 2% e 3,4% abaixo nesta malha; converge ao refinar
    }

    /// <summary>
    /// Nervuras giradas em relação à malha: a casca equivalente flete e torce nos eixos das nervuras, e não nos do elemento. Confere com
    /// o material ortotrópico de mesma rigidez girado (E nas duas direções, ν₁₂ = 0 e G reduzido; Jones, Mechanics of Composite
    /// Materials, 2ª ed., seção 2.6). Painel de 8 × 8 m apoiado nos quatro lados: antes a flecha era a mesma em qualquer direção.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(-60)]
    public void Nervuras_giradas_fletem_na_direcao_delas(double degrees)
    {
        const double a = 8, t = 0.2, twist = 0.1;
        var material = new Material("C30", 27e6, ShearModulus: 11.25e6);
        var direction = new Vector3(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180), 0);
        (double Uz, double Mx, double Mxy) Centre(bool orthotropic)
        {
            var model = new StructuralModel();
            int Id(int i, int j) => 9 * j + i + 1;
            for (var j = 0; j <= 8; j++)
                for (var i = 0; i <= 8; i++)
                {
                    var n = model.AddNode(Id(i, j), a * i / 8, a * j / 8, 0);
                    if (i % 8 == 0 || j % 8 == 0)
                        model.AddSupport(new Support(n, [i + j == 0, i + j == 0 || (i, j) == (8, 0), true, false, false, false]));
                }

            var load = model.AddLoadCase(new LoadCase("q"));
            for (var j = 0; j < 8; j++)
                for (var i = 0; i < 8; i++)
                {
                    Node N(int di, int dj) => model.GetNode(Id(i + di, j + dj));
                    var g = material.ShearModulus;
                    var shell = orthotropic
                        ? new ShellElement(8 * j + i + 1, N(0, 0), N(1, 0), N(1, 1), N(0, 1), t, material)
                            { Orthotropy = new OrthotropicMaterial(material.ElasticModulus, material.ElasticModulus, 0, twist * g, g, g), MaterialDirection = direction }
                        : new ShellElement(8 * j + i + 1, N(0, 0), N(1, 0), N(1, 1), N(0, 1), t, material)
                            { Modifiers = new ShellModifiers { Twist = twist, Ribbed = true, Direction = direction } };
                    load.Add(new ShellPressure(model.AddShell(shell), -10));
                }

            var r = LinearStaticAnalysis.Run(model, load);
            var m = r.Shell(8 * 2 + 2 + 1);
            return (r.Displacement(Id(4, 4)).Uz, m.Mx, m.Mxy);
        }

        var (ribs, reference) = (Centre(false), Centre(true));
        Near(reference.Uz, ribs.Uz, relative: 1e-6);
        Near(reference.Mx, ribs.Mx, relative: 1e-6);
        Near(reference.Mxy, ribs.Mxy, relative: 1e-6);
    }

    private static Material Iso(double e, double nu, double density = 0, double alpha = 0) =>
        new("isotrópico", e, 0, e / (2 * (1 + nu)), alpha, density);

    private static Support Fix(Node n, bool ux = false, bool uy = false, bool uz = false, bool rx = false, bool ry = false, bool rz = false) =>
        new(n, new[] { ux, uy, uz, rx, ry, rz });

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    // ---------------------------------------------------------------- malha automática

    /// <summary>A divisão do painel que cairia a 1 mm da linha de um nó já lançado vai para ela, na grade e no lado inclinado.</summary>
    [Fact]
    public void Divisao_da_malha_aproveita_a_linha_de_no_quase_no_mesmo_lugar()
    {
        var props = new PanelProperties(0.12, Iso(30e6, 0.2));
        var model = new StructuralModel();
        model.AddNode(1, 0.975, 5, 0); // fora do painel, no mesmo plano
        PanelMesher.Rectilinear(model, new[] { V(0, 0, 0), V(1.952, 0, 0), V(1.952, 1, 0), V(0, 1, 0) }, 0.5, props);
        Assert.Equal(new[] { 0, 0.488, 0.975, 1.464, 1.952 }, model.Nodes.Select(n => Math.Round(n.X, 6)).Distinct().Order());
        PanelMesher.Polygon(model, new[] { V(0, 0, 0), V(0.3, -1, 0), V(1.952, -1, 0), V(1.952, 0, 0) }, 0.5, props);
        Assert.DoesNotContain(model.Nodes, n => Math.Abs(n.X - 0.976) < 1e-6);
    }

    /// <summary>Nó de viga 0,3 mm fora de um lado inclinado (arredondamento das coordenadas): o contorno passa por ele.</summary>
    [Theory]
    [InlineData(3e-4)]
    [InlineData(-3e-4)]
    public void Contorno_inclinado_passa_pelo_no_da_viga_fora_da_reta_por_arredondamento(double off)
    {
        var (c, s) = (Math.Cos(0.4), Math.Sin(0.4));
        Vector3 P(double x, double y) => V(x * c - y * s, x * s + y * c, 0);
        var model = new StructuralModel();
        var p = P(1.7, off);
        var node = model.AddNode(1, p.X, p.Y, p.Z);
        var mesh = PanelMesher.Polygon(model, new[] { P(0, 0), P(4, 0), P(4.5, 3), P(0, 3) }, 0.5, new PanelProperties(0.12, Iso(30e6, 0.2)),
            through: off > 0 ? new[] { p } : null);
        Assert.Contains(node, mesh.BoundaryNodes);
        Vector3 At(Node n) => V(n.X, n.Y, n.Z);
        double Area(ShellElement e) => Vector3.Cross(At(e.Nodes[1]) - At(e.Nodes[0]), At(e.Nodes[2]) - At(e.Nodes[0])).Length / 2;
        Assert.Equal(12.75, mesh.Shells.Sum(Area), 2);
        Assert.True(mesh.Shells.Min(Area) > 0.01, "sobrou uma tira sem espessura no contorno");
    }

    /// <summary>
    /// Malha automática: dois painéis vizinhos compartilham os nós do lado comum, a abertura retira os elementos e os
    /// nós soltos, e a barra sobre o lado é dividida nos nós da malha.
    /// </summary>
    [Fact]
    public void Malha_automatica_de_paineis_reaproveita_nos_e_divide_barras()
    {
        var model = new StructuralModel();
        var mat = Iso(30e6, 0.2);
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 4, 0, 0);
        model.AddMember(new Member(1, a, b, SpaceSection, Steel3D) { ConnectionAtEnd = EndConnection.Pinned });
        var props = new PanelProperties(0.12, mat);

        var p1 = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(4, 0, 0), V(4, 3, 0), V(0, 3, 0), 4, 3, props);
        Assert.Equal(12, p1.Shells.Count);
        Assert.Equal(20, model.Nodes.Count); // os dois nós da barra foram reaproveitados
        Assert.Same(a, p1.Grid[0, 0]);
        Assert.Same(b, p1.Grid[4, 0]);

        // Painel vizinho (parede no plano XZ sobre o lado y = 0): os 5 nós do lado comum são os mesmos.
        var p2 = PanelMesher.QuadrilateralBySize(model, V(0, 0, 0), V(4, 0, 0), V(4, 0, 2), V(0, 0, 2), 1.0, props);
        Assert.Equal(8, p2.Shells.Count);
        Assert.Equal(20 + 10, model.Nodes.Count);
        Assert.Equal(p1.Edge(0).Select(n => n.Id), p2.Edge(0).Select(n => n.Id));

        // Abertura de 1 × 1 no meio de um painel de 3 × 3: some o elemento central, ficam os 16 nós.
        var other = new StructuralModel();
        var open = PanelMesher.Quadrilateral(
            other, V(0, 0, 0), V(3, 0, 0), V(3, 3, 0), V(0, 3, 0), 3, 3, props, c => c.X > 1 && c.X < 2 && c.Y > 1 && c.Y < 2);
        Assert.Equal(8, open.Shells.Count);
        Assert.Equal(16, other.Nodes.Count);

        var split = PanelMesher.SplitMembersAtNodes(model);
        var pieces = split[1];
        Assert.Equal(4, pieces.Count);
        Assert.Equal(1, pieces[0].Id);
        Assert.Same(a, pieces[0].Start);
        Assert.Same(b, pieces[3].End);
        Assert.Equal(EndConnection.Rigid, pieces[0].ConnectionAtEnd);
        Assert.Equal(EndConnection.Pinned, pieces[3].ConnectionAtEnd);
        Assert.Equal(4, model.Members.Count);
        Assert.DoesNotContain(model.Validate(), i => i.Code is "CASCA_INVALIDA" or "NO_SOLTO");
    }

    /// <summary>
    /// Laje em L com abertura, malhada pelo contorno: a área dos elementos é a área da laje, os vértices são nós, e a
    /// reação total sob carga uniforme e carga de parede em linha fecha com o carregamento.
    /// </summary>
    [Fact]
    public void Malha_de_laje_em_L_com_abertura_e_carga_de_parede()
    {
        var model = new StructuralModel();
        var props = new PanelProperties(0.15, Iso(30e6, 0.2));
        var outline = new[] { V(0, 0, 3), V(6, 0, 3), V(6, 4, 3), V(2.5, 4, 3), V(2.5, 7, 3), V(0, 7, 3) };
        var opening = new[] { V(4, 1, 3), V(5, 1, 3), V(5, 2.2, 3), V(4, 2.2, 3) };
        // A parede vai de (0; 2) a (4; 2): os dois pontos entram como passagem obrigatória da malha.
        var mesh = PanelMesher.Rectilinear(model, outline, 0.5, props, new[] { opening }, new[] { V(0, 2, 3), V(4, 2, 3) });
        var area = 6 * 4 + 2.5 * 3 - 1 * 1.2;
        Near(area, mesh.Shells.Sum(s => s.Area), relative: 1e-12);
        Assert.All(mesh.Shells, s => Assert.True(Math.Max(
            (V(s.Nodes[1].X, s.Nodes[1].Y, 0) - V(s.Nodes[0].X, s.Nodes[0].Y, 0)).Length,
            (V(s.Nodes[3].X, s.Nodes[3].Y, 0) - V(s.Nodes[0].X, s.Nodes[0].Y, 0)).Length) <= 0.5 + 1e-9));
        foreach (var vertex in outline.Concat(opening))
        {
            Assert.Contains(model.Nodes, n => Math.Abs(n.X - vertex.X) < 1e-9 && Math.Abs(n.Y - vertex.Y) < 1e-9);
        }

        Assert.All(mesh.Shells, s => Near(1.0, s.LocalAxes().Z.Z)); // normal para cima (contorno anti-horário)

        // Apoios nos nós do contorno externo; carga de 5 kN/m² e parede de 8 kN/m de (0; 2) a (4; 2).
        foreach (var n in model.Nodes.Where(n => n.X == 0 || n.Y == 0 || n.X == 6 || n.Y == 7))
        {
            model.AddSupport(Support.Pinned(n));
        }

        var lc = new LoadCase("q + parede");
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -5, ShellLoadDirection.GlobalZ));
        }

        lc.AddLineLoad(mesh.Shells, V(0, 2, 3), V(4, 2, 3), V(0, 0, -8));
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(5 * area + 8 * 4, r.Reactions.Sum(x => x.Fz), relative: 1e-9);

        // Linha fora dos lados da malha e contorno inclinado: erros claros.
        Assert.Throws<ArgumentException>(() => new LoadCase("x").AddLineLoad(mesh.Shells, V(0, 2.1, 3), V(4, 2.1, 3), V(0, 0, -8)));
        Assert.Throws<NotSupportedException>(() => PanelMesher.Rectilinear(
            new StructuralModel(), new[] { V(0, 0, 0), V(4, 0, 0), V(5, 3, 0), V(0, 3, 0) }, 0.5, props));
    }

    /// <summary>
    /// Carga em linha no lado de uma faixa em balanço (ν = 0): carga de borda p por metro na ponta, com flecha
    /// p·b·L³/(3·E·I) mais a parcela de cortante, e carga linear de borda com a resultante (q1 + q2)·L/2.
    /// </summary>
    [Fact]
    public void Carga_em_linha_no_lado_do_elemento()
    {
        const double e = 30e6, length = 3.0, width = 1.0, t = 0.2, p = 12.0;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 24, 2, new PanelProperties(t, Iso(e, 0)));
        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(Support.Fixed(n));
        }

        var lc = new LoadCase("borda").AddLineLoad(mesh.Shells, V(length, 0, 0), V(length, width, 0), V(0, 0, -p));
        var r = LinearStaticAnalysis.Run(model, lc);
        var inertia = width * t * t * t / 12;
        var expected = p * width * Math.Pow(length, 3) / (3 * e * inertia) + p * width * length / (5.0 / 6 * e / 2 * width * t);
        Near(expected, -r.Displacement(mesh.Edge(1)[1].Id).Uz, relative: 5e-3);

        var first = mesh.Shells[0];
        var linear = new LoadCase("linear").Add(new ShellEdgeLoad(first, 0, V(0, 0, -4)) { ForceAtEnd = V(0, 0, -10) });
        var rl = LinearStaticAnalysis.Run(model, linear);
        Near(7 * first.Nodes[1].X, rl.Reactions.Sum(x => x.Fz), relative: 1e-9);
    }

    // ---------------------------------------------------------------- viga excêntrica sob a laje

    /// <summary>
    /// Viga T: laje de 1,0 × 0,12 m em cascas e nervura de 0,20 × 0,50 m em barras com o eixo 0,31 m abaixo do plano
    /// médio da laje (trechos rígidos verticais), biapoiada com 8 m e carga de 10 kN/m² na laje. Com ν = 0, a teoria
    /// de vigas com a seção composta (Steiner) dá I = Ib + Is + Ab·As/(Ab + As)·d², a flecha 5·w·L⁴/(384·E·I), o
    /// esforço normal da nervura N = M·Ab·zb/I e o momento da nervura M·Ib/I (teorema dos eixos paralelos; Hibbeler,
    /// Resistência dos Materiais, 7ª ed., cap. 6 e apêndice A).
    /// </summary>
    [Fact]
    public void Viga_excentrica_sob_a_laje_trabalha_como_viga_T()
    {
        const double e = 30e6, span = 8, width = 1.0, t = 0.12, bw = 0.2, h = 0.5, q = 10;
        var d = t / 2 + h / 2;
        var model = new StructuralModel();
        var concrete = Iso(e, 0);
        var rib = new Section("nervura 20×50", bw * h, bw * h * h * h / 12, h * bw * bw * bw / 12, 1e-3);
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, span, 0, 0);
        model.AddMember(new Member(1, n1, n2, rib, concrete) { OffsetAtStart = V(0, 0, -d), OffsetAtEnd = V(0, 0, -d) });
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, -width / 2, 0), V(span, -width / 2, 0), V(span, width / 2, 0), V(0, width / 2, 0), 32, 2, new PanelProperties(t, concrete));
        var pieces = PanelMesher.SplitMembersAtNodes(model)[1];
        Assert.Equal(32, pieces.Count);

        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(Fix(n, ux: ReferenceEquals(n, n1), uy: ReferenceEquals(n, n1), uz: true));
        }

        foreach (var n in mesh.Edge(1))
        {
            model.AddSupport(Fix(n, uy: ReferenceEquals(n, n2), uz: true));
        }

        var lc = new LoadCase("q");
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -q, ShellLoadDirection.GlobalZ));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());

        double ab = bw * h, asl = width * t, ib = bw * h * h * h / 12, isl = width * t * t * t / 12;
        var inertia = ib + isl + ab * asl / (ab + asl) * d * d;
        var w = q * width;
        var deflection = 5 * w * Math.Pow(span, 4) / (384 * e * inertia);
        var moment = w * span * span / 8;
        var mid = mesh.Grid[16, 1]!;
        _out.WriteLine($"flecha {-r.Displacement(mid.Id).Uz:E5} (viga T {deflection:E5})");
        Near(deflection, -r.Displacement(mid.Id).Uz, relative: 0.01);

        // Esforços da nervura no meio do vão (média dos dois trechos vizinhos, por causa do N constante por trecho).
        var left = r.InternalForcesAt(pieces[15].Id, pieces[15].Length);
        var right = r.InternalForcesAt(pieces[16].Id, 0);
        var normal = moment * ab * (d * asl / (ab + asl)) / inertia;
        _out.WriteLine($"N nervura {(left.N + right.N) / 2:F2} (teoria {normal:F2}); M nervura {left.My:F2} (teoria {moment * ib / inertia:F2})");
        Near(normal, (left.N + right.N) / 2, relative: 0.01);
        Near(moment * ib / inertia, (left.My + right.My) / 2, relative: 0.02);

        // Sem a excentricidade, as inércias só se somam: a flecha cresce na razão das inércias.
        var flat = new StructuralModel();
        var f1 = flat.AddNode(1, 0, 0, 0);
        var f2 = flat.AddNode(2, span, 0, 0);
        flat.AddMember(new Member(1, f1, f2, rib, concrete));
        var flatMesh = PanelMesher.Quadrilateral(
            flat, V(0, -width / 2, 0), V(span, -width / 2, 0), V(span, width / 2, 0), V(0, width / 2, 0), 32, 2, new PanelProperties(t, concrete));
        PanelMesher.SplitMembersAtNodes(flat);
        foreach (var n in flatMesh.Edge(3))
        {
            flat.AddSupport(Fix(n, ux: ReferenceEquals(n, f1), uy: ReferenceEquals(n, f1), uz: true));
        }

        foreach (var n in flatMesh.Edge(1))
        {
            flat.AddSupport(Fix(n, uy: ReferenceEquals(n, f2), uz: true));
        }

        var flatCase = new LoadCase("q");
        foreach (var s in flatMesh.Shells)
        {
            flatCase.Add(new ShellPressure(s, -q, ShellLoadDirection.GlobalZ));
        }

        var rf = LinearStaticAnalysis.Run(flat, flatCase);
        Near(5 * w * Math.Pow(span, 4) / (384 * e * (ib + isl)), -rf.Displacement(flatMesh.Grid[16, 1]!.Id).Uz, relative: 0.01);
    }

    /// <summary>
    /// Pavimento completo montado como a interface vai montar: laje de 6 × 4 m malhada por tamanho, quatro vigas de
    /// borda excêntricas (20 × 50 sob a laje de 12 cm) divididas nos nós da malha e quatro pilares. Conferências que
    /// não dependem de malha: as reações somam o peso próprio (laje, vigas e pilares) mais a sobrecarga, os quatro
    /// pilares recebem a mesma carga (dupla simetria) e a análise modal e a de 2ª ordem rodam no mesmo modelo.
    /// </summary>
    [Fact]
    public void Pavimento_com_laje_vigas_excentricas_e_pilares()
    {
        const double lx = 6, ly = 4, storey = 3, t = 0.12, bw = 0.2, h = 0.5, gamma = 25, live = 3;
        var concrete = new Material("C30", 27e6, gamma, 27e6 / 2.4, 1e-5, gamma / 9.80665);
        var beam = new Section("V 20×50", bw * h, bw * h * h * h / 12, h * bw * bw * bw / 12, 2.6e-3);
        var column = new Section("P 30×30", 0.09, 6.75e-4, 6.75e-4, 1.14e-3);
        var model = new StructuralModel();
        var corners = new[] { (0.0, 0.0), (lx, 0.0), (lx, ly), (0.0, ly) };
        var top = corners.Select((c, i) => model.AddNode(i + 1, c.Item1, c.Item2, storey)).ToArray();
        var bottom = corners.Select((c, i) => model.AddNode(i + 5, c.Item1, c.Item2, 0)).ToArray();
        var drop = V(0, 0, -(t / 2 + h / 2));
        for (var i = 0; i < 4; i++)
        {
            model.AddSupport(Support.Fixed(bottom[i]));
            model.AddMember(new Member(i + 1, bottom[i], top[i], column, concrete));
            model.AddMember(new Member(i + 5, top[i], top[(i + 1) % 4], beam, concrete) { OffsetAtStart = drop, OffsetAtEnd = drop });
        }

        var mesh = PanelMesher.QuadrilateralBySize(
            model, V(0, 0, storey), V(lx, 0, storey), V(lx, ly, storey), V(0, ly, storey), 0.5, new PanelProperties(t, concrete));
        Assert.Equal(12 * 8, mesh.Shells.Count);
        var split = PanelMesher.SplitMembersAtNodes(model);
        Assert.Equal(4, split.Count);
        Assert.Equal(4 + 2 * 12 + 2 * 8, model.Members.Count);

        var lc = new LoadCase("g + q", includeSelfWeight: true);
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -live, ShellLoadDirection.GlobalZ));
        }

        model.AddLoadCase(lc);
        Assert.DoesNotContain(model.Validate(), i => i.Severity == Reacao.Core.Validation.IssueSeverity.Error);
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        var weight = gamma * (lx * ly * t + 2 * (lx + ly) * bw * h + 4 * storey * 0.09) + live * lx * ly;
        Near(weight, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
        foreach (var b in bottom)
        {
            Near(weight / 4, r.Reactions.Single(x => x.NodeId == b.Id).Fz, relative: 1e-6);
        }

        var centre = mesh.Grid[6, 4]!;
        Assert.True(r.Displacement(centre.Id).Uz < r.Displacement(mesh.Grid[6, 0]!.Id).Uz); // a laje desce mais que a viga
        var stress = r.ShellStressAtNode(centre.Id);
        Assert.True(stress.Bottom.Sx > 0 && stress.Top.Sx < stress.Bottom.Sx); // momento positivo no meio da laje

        var second = PDeltaAnalysis.Run(model, lc);
        Assert.True(-second.Displacement(centre.Id).Uz >= -r.Displacement(centre.Id).Uz * 0.999);
        var modal = ModalAnalysis.Run(model, 3);
        Near(weight - live * lx * ly, modal.TotalMass * 9.80665, relative: 1e-9);
        Assert.True(modal.Modes[0].Frequency > 0.5 && modal.Modes[0].Frequency < 50);
        _out.WriteLine($"flecha no centro {-r.Displacement(centre.Id).Uz * 1000:F3} mm; f1 = {modal.Modes[0].Frequency:F2} Hz");
    }

    // ---------------------------------------------------------------- tensões nas faces

    /// <summary>
    /// Tensões nas faces: faixa em balanço (ν = 0) com força na ponta para baixo e tração axial. No centro de um
    /// elemento a x do engaste, σ = N/t ± 6·M/t² com M = P·(L − x)/b; a face de cima (+z) é a tracionada pela flexão.
    /// Tensões principais e de von Mises conferidas com o círculo de Mohr (Hibbeler, Resistência dos Materiais,
    /// 7ª ed., cap. 9 e 10).
    /// </summary>
    [Fact]
    public void Tensoes_nas_faces_da_casca()
    {
        const double e = 200e6, length = 2.0, width = 0.5, t = 0.05, p = 3.0, axial = 40.0;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 20, 2, new PanelProperties(t, Iso(e, 0)));
        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(Support.Fixed(n));
        }

        var lc = new LoadCase("ponta");
        var tip = mesh.Edge(1);
        double[] share = { 0.25, 0.5, 0.25 };
        for (var i = 0; i < 3; i++)
        {
            lc.Add(new NodalLoad(tip[i], Fx: axial * share[i], Fz: -p * share[i]));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var shell = mesh.Shells[5]; // primeira fileira, sexto elemento: centro em x = 0,55
        var x = shell.LocalAxes().Center.X;
        var bending = 6 * (p * (length - x) / width) / (t * t);
        var membrane = axial / width / t;
        var s = r.ShellStress(shell.Id);
        Near(membrane + bending, s.Top.Sx, relative: 2e-3);
        Near(membrane - bending, s.Bottom.Sx, relative: 2e-3);
        Near(membrane, s.Middle.Sx, relative: 1e-6);
        Near(1.5 * (p / width) / t, Math.Abs(s.ShearXz), relative: 1e-3);

        var face = new ShellFaceStress(80, -40, 30);
        var radius = Math.Sqrt(60 * 60 + 30 * 30);
        Near(20 + radius, face.Principal1);
        Near(20 - radius, face.Principal2);
        Near(Math.Sqrt(80 * 80 + 80 * 40 + 40 * 40 + 3 * 30 * 30), face.VonMises);
        Near(0.5 * Math.Atan2(60, 120), face.PrincipalAngle);
    }

    // ---------------------------------------------------------------- cargas variáveis e concentradas

    /// <summary>
    /// Empuxo hidrostático: parede em balanço de altura H com água até o topo (ν = 0, faixa de largura b). Solução de
    /// viga com carga triangular: cortante na base γ·H²·b/2, momento γ·H³·b/6 e flecha no topo q0·H⁴/(30·E·I)
    /// (Hibbeler, Análise das Estruturas, 8ª ed., tabela de deflexões da contracapa).
    /// </summary>
    [Fact]
    public void Empuxo_hidrostatico_em_parede_em_balanco()
    {
        const double e = 30e6, height = 4.0, width = 1.0, t = 0.3, gamma = 10.0;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(width, 0, 0), V(width, 0, height), V(0, 0, height), 2, 20, new PanelProperties(t, Iso(e, 0)));
        foreach (var n in mesh.Edge(0))
        {
            model.AddSupport(Support.Fixed(n));
        }

        // Normal dos elementos: (1,0,0) × (0,0,1) = −Y. A água fica do lado +Y e empurra no sentido da normal.
        var lc = new LoadCase("água").AddHydrostatic(mesh.Shells, gamma, height);
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(gamma * height * height * width / 2, r.Reactions.Sum(x => x.Fy), relative: 1e-9);
        Near(gamma * Math.Pow(height, 3) * width / 6, Math.Abs(r.Reactions.Sum(x => x.Mx)), relative: 5e-3);
        var inertia = width * t * t * t / 12;
        var top = mesh.Edge(2)[1];
        var bendingOnly = gamma * height * Math.Pow(height, 4) / (30 * e * inertia);
        // Parcela de cortante (Mindlin): ∫V/(k·G·A) = γ·H³/(6·k·G·A).
        var shearPart = gamma * Math.Pow(height, 3) / 6 / (5.0 / 6 * e / 2 * width * t);
        _out.WriteLine($"flecha no topo {-r.Displacement(top.Id).Uy:E5} (viga {bendingOnly + shearPart:E5})");
        Near(bendingOnly + shearPart, -r.Displacement(top.Id).Uy, relative: 5e-3);

        // Nível d'água a meia altura: só a metade de baixo é carregada.
        var half = new LoadCase("meia altura").AddHydrostatic(mesh.Shells, gamma, height / 2);
        var rh = LinearStaticAnalysis.Run(model, half);
        Near(gamma * height * height / 4 * width / 2, rh.Reactions.Sum(x => x.Fy), relative: 1e-9);
    }

    /// <summary>
    /// Força concentrada no interior de um elemento: placa quadrada simplesmente apoiada com carga num ponto qualquer
    /// (ξ, η). Série de Navier, w = 4·P/(π⁴·a·b·D)·ΣΣ sen(mπξ/a)·sen(nπη/b)·sen(mπx/a)·sen(nπy/b)/(m²/a² + n²/b²)²
    /// (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 29, eq. 133), conferida em nós
    /// afastados da carga.
    /// </summary>
    [Fact]
    public void Forca_concentrada_no_interior_do_elemento()
    {
        const double e = 30e6, nu = 0.3, side = 6.0, t = 0.15, p = 100.0, px = 3.3, py = 2.9;
        const int n = 15;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(side, 0, 0), V(side, side, 0), V(0, side, 0), n, n, new PanelProperties(t, Iso(e, nu)) { ThinPlate = true });
        for (var edge = 0; edge < 4; edge++)
        {
            foreach (var node in mesh.Edge(edge))
            {
                if (model.GetSupport(node.Id) is null)
                {
                    model.AddSupport(Fix(node, ux: true, uy: true, uz: true));
                }
            }
        }

        // Elemento que contém o ponto: coluna 8 (x de 3,2 a 3,6) e fileira 7 (y de 2,8 a 3,2).
        var loaded = mesh.Shells[7 * n + 8];
        var lc = new LoadCase("P").Add(new ShellPointLoad(loaded, V(px, py, 0), V(0, 0, -p)));
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(p, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
        // Momento das reações em torno dos eixos: a carga está mesmo em (px, py).
        Near(p * px, r.Reactions.Sum(x => x.Fz * model.GetNode(x.NodeId).X), relative: 1e-9);
        Near(p * py, r.Reactions.Sum(x => x.Fz * model.GetNode(x.NodeId).Y), relative: 1e-9);

        var rigidity = e * t * t * t / (12 * (1 - nu * nu));
        double Navier(double x, double y)
        {
            var sum = 0.0;
            for (var m = 1; m <= 200; m++)
            {
                for (var k = 1; k <= 200; k++)
                {
                    sum += Math.Sin(m * Math.PI * px / side) * Math.Sin(k * Math.PI * py / side)
                        * Math.Sin(m * Math.PI * x / side) * Math.Sin(k * Math.PI * y / side)
                        / Math.Pow((m * m + k * k) / (side * side), 2);
                }
            }

            return 4 * p / (Math.Pow(Math.PI, 4) * side * side * rigidity) * sum;
        }

        foreach (var (i, j) in new[] { (4, 4), (11, 10), (7, 12), (5, 8) })
        {
            var node = mesh.Grid[i, j]!;
            var w = -r.Displacement(node.Id).Uz;
            _out.WriteLine($"nó ({node.X:F1}; {node.Y:F1}): w = {w:E5} (Navier {Navier(node.X, node.Y):E5})");
            Near(Navier(node.X, node.Y), w, relative: 0.02);
        }

        // Ponto fora do elemento: erro claro.
        var wrong = new LoadCase("fora").Add(new ShellPointLoad(loaded, V(0.1, 0.1, 0), V(0, 0, -p)));
        Assert.Throws<ArgumentException>(() => LinearStaticAnalysis.Run(model, wrong));
    }

    // ---------------------------------------------------------------- base que descola

    /// <summary>
    /// Sapata rígida sobre base que não resiste à tração, com carga fora do núcleo central (e > L/6). Equilíbrio
    /// com pressão triangular: comprimento de contato c = 3·(L/2 − e) e pressão máxima 2·P/(b·c) (estática; Bowles,
    /// Foundation Analysis and Design, 5ª ed., cap. 8, sapatas com carga excêntrica).
    /// </summary>
    [Fact]
    public void Sapata_rigida_com_carga_fora_do_nucleo_descola_da_base()
    {
        const double length = 2.0, width = 1.0, k = 10000.0, p = 100.0, ecc = 0.5;
        var model = new StructuralModel();
        var props = new PanelProperties(1.0, Iso(30e9, 0.2)) { FoundationModulus = k, FoundationContact = FoundationContact.BelowOnly };
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 40, 2, props);
        model.AddSupport(Fix(mesh.Grid[0, 0]!, ux: true, uy: true));
        model.AddSupport(Fix(mesh.Grid[40, 0]!, uy: true));

        // Carga na linha média, a 0,5 m do centro (x = 1,5), aplicada no nó do eixo.
        var lc = new LoadCase("P").Add(new NodalLoad(mesh.Grid[30, 1]!, Fz: -p));
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied(1e-7));
        var contact = 3 * (length / 2 - ecc);
        var pressure = 2 * p / (width * contact);
        var edge = -r.Displacement(mesh.Grid[40, 1]!.Id).Uz;
        var lifted = r.Displacement(mesh.Grid[0, 1]!.Id).Uz;
        _out.WriteLine($"pressão na borda {edge * k:F2} (teoria {pressure:F2}); levantamento {lifted:E4} (teoria {pressure / k / contact * (length - contact):E4})");
        Near(pressure, edge * k, relative: 0.02);
        Near(pressure / k / contact * (length - contact), lifted, relative: 0.03);
        Assert.Contains(r.Notes, note => note.Contains("descoladas"));

        // Fluência e etapas com fluência são lineares: recusam a base que descola, como nas barras, em vez de deixá-la puxar.
        Assert.Throws<NotSupportedException>(() => CreepAnalysis.Run(model, lc, new Dictionary<Member, CreepProperties>()));
        Assert.Throws<NotSupportedException>(() => StagedConstructionAnalysis.RunWithCreep(
            model, [new ConstructionStage("tudo") { Loads = lc }], new Dictionary<Member, TimeProperties>(), 1000));

        // Com base nos dois sentidos a distribuição é linear com tração: P/A·(1 ± 6e/L).
        var both = new StructuralModel();
        var bothMesh = PanelMesher.Quadrilateral(
            both, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 40, 2, props with { FoundationContact = FoundationContact.Both });
        both.AddSupport(Fix(bothMesh.Grid[0, 0]!, ux: true, uy: true));
        both.AddSupport(Fix(bothMesh.Grid[40, 0]!, uy: true));
        var rb = LinearStaticAnalysis.Run(both, new LoadCase("P").Add(new NodalLoad(bothMesh.Grid[30, 1]!, Fz: -p)));
        Near(p / (length * width) * (1 + 6 * ecc / length), -rb.Displacement(bothMesh.Grid[40, 1]!.Id).Uz * k, relative: 0.01);
    }

    // ---------------------------------------------------------------- ortotropia em qualquer direção

    /// <summary>
    /// Material ortotrópico fora dos eixos do elemento: tração simples numa chapa com a direção 1 a um ângulo θ do
    /// eixo x. Módulo aparente 1/Ex = cos⁴θ/E1 + (1/G12 − 2·ν12/E1)·sen²θ·cos²θ + sen⁴θ/E2 (Jones, Mechanics of
    /// Composite Materials, 2ª ed., seção 2.6). O estado de tensão é uniforme, de modo que o resultado é exato em
    /// quadriláteros e em triângulos; a dilatação térmica livre segue αx = α1·cos²θ + α2·sen²θ.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ortotropia_girada_modulo_aparente_e_dilatacao(bool triangles)
    {
        const double e1 = 40e6, e2 = 10e6, nu12 = 0.25, g12 = 5e6, t = 0.01, sigma = 1000.0, lx = 2.0, ly = 1.0;
        const double a1 = 1e-5, a2 = 3e-5;
        var theta = 30 * Math.PI / 180;
        var ortho = new OrthotropicMaterial(e1, e2, nu12, g12, g12, g12) { ThermalExpansion1 = a1, ThermalExpansion2 = a2 };
        var direction = V(Math.Cos(theta), Math.Sin(theta), 0);

        var model = new StructuralModel();
        var mat = Iso(e1, 0.25);
        const int nx = 4, ny = 2;
        var grid = new Node[nx + 1, ny + 1];
        var id = 0;
        for (var i = 0; i <= nx; i++)
        {
            for (var j = 0; j <= ny; j++)
            {
                grid[i, j] = model.AddNode(++id, lx * i / nx, ly * j / ny, 0);
            }
        }

        var shells = new List<ShellElement>();
        ShellElement Add(params Node[] n)
        {
            var s = n.Length == 3
                ? new ShellElement(shells.Count + 1, n[0], n[1], n[2], t, mat) { Orthotropy = ortho, MaterialDirection = direction }
                : new ShellElement(shells.Count + 1, n[0], n[1], n[2], n[3], t, mat) { Orthotropy = ortho, MaterialDirection = direction };
            shells.Add(model.AddShell(s));
            return s;
        }

        for (var i = 0; i < nx; i++)
        {
            for (var j = 0; j < ny; j++)
            {
                if (triangles)
                {
                    Add(grid[i, j], grid[i + 1, j], grid[i + 1, j + 1]);
                    Add(grid[i + 1, j + 1], grid[i, j + 1], grid[i, j]); // x local invertido: a direção global não muda
                }
                else if ((i + j) % 2 == 0)
                {
                    Add(grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]);
                }
                else
                {
                    Add(grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1], grid[i, j]); // eixos locais girados de 90°
                }
            }
        }

        // Apoios isostáticos no plano; fora do plano, tudo preso.
        foreach (var n in model.Nodes)
        {
            model.AddSupport(Fix(n, ux: n == grid[0, 0], uy: n == grid[0, 0] || n == grid[nx, 0], uz: true, rx: true, ry: true));
        }

        var lc = new LoadCase("tração");
        for (var j = 0; j <= ny; j++)
        {
            var share = sigma * t * ly / ny * (j == 0 || j == ny ? 0.5 : 1.0);
            lc.Add(new NodalLoad(grid[nx, j], Fx: share));
            lc.Add(new NodalLoad(grid[0, j], Fx: -share));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        double c = Math.Cos(theta), s2 = Math.Sin(theta);
        var apparent = 1 / (Math.Pow(c, 4) / e1 + (1 / g12 - 2 * nu12 / e1) * s2 * s2 * c * c + Math.Pow(s2, 4) / e2);
        var strain = (r.Displacement(grid[nx, 0].Id).Ux - r.Displacement(grid[0, 0].Id).Ux) / lx;
        Near(sigma / apparent, strain, relative: 1e-8);

        // Dilatação livre: sem tensões, com alongamento αx·ΔT em x.
        var heat = new LoadCase("ΔT");
        foreach (var shell in shells)
        {
            heat.Add(new ShellTemperature(shell, 50));
        }

        var rt = LinearStaticAnalysis.Run(model, heat);
        var free = (rt.Displacement(grid[nx, 0].Id).Ux - rt.Displacement(grid[0, 0].Id).Ux) / lx;
        Near((a1 * c * c + a2 * s2 * s2) * 50, free, relative: 1e-8);
        foreach (var shell in shells)
        {
            var f = rt.Shell(shell.Id);
            Assert.True(Math.Abs(f.Nx) + Math.Abs(f.Ny) + Math.Abs(f.Nxy) < 1e-6 * e1 * t * a2 * 50);
        }
    }

    /// <summary>
    /// Placa empenada livre (z = 0,1·x·y, quatro quadriláteros), aquecida por igual e retraída: dilatação livre, cada nó
    /// desloca α·ΔT (ou a deformação livre) vezes a sua distância ao nó preso, também na vertical (deformação homogênea), a menos
    /// de 3% do maior deslocamento (o plano médio do elemento empenado não é exato).
    /// O elemento empenado leva a carga à projeção do nó no plano médio; sem o momento do desvio, a quina subia 12,7 mm em
    /// vez de 0,12 mm (relato da ponte com o OpenSees, que dá 0,12).
    /// </summary>
    [Theory]
    [InlineData(30.0, 0.0)]
    [InlineData(0.0, -4e-4)]
    public void Placa_empenada_livre_dilata_sem_tensao(double dt, double shrinkage)
    {
        const double alpha = 1e-5;
        var model = new StructuralModel();
        var material = Iso(30e6, 0.2, 0, alpha);
        var nodes = new Node[3, 3];
        var id = 0;
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                nodes[i, j] = model.AddNode(++id, i, j, 0.1 * i * j);
        var lc = new LoadCase("ΔT");
        var shells = new List<ShellElement>();
        for (var i = 0; i < 2; i++)
            for (var j = 0; j < 2; j++)
            {
                var shell = model.AddShell(new ShellElement(shells.Count + 1, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], 0.2, material));
                shells.Add(shell);
                if (dt != 0)
                    lc.Add(new ShellTemperature(shell, dt));
            }

        model.AddSupport(Support.Fixed(nodes[0, 0]));
        var r = LinearStaticAnalysis.RunOnce(model, lc,
            new LinearStaticAnalysis.SolveOptions { ShellFreeStrain = shrinkage == 0 ? null : shells.ToDictionary(x => x.Id, _ => shrinkage) }, out _);
        var strain = alpha * dt + shrinkage;
        var largest = Math.Abs(strain) * Math.Sqrt(2 * 2 + 2 * 2 + 0.4 * 0.4);
        foreach (var n in nodes)
        {
            var d = r.Displacement(n.Id);
            Near(strain * n.X, d.Ux, absolute: 0.03 * largest);
            Near(strain * n.Y, d.Uy, absolute: 0.03 * largest);
            Near(strain * n.Z, d.Uz, absolute: 0.03 * largest);
        }
    }

    // ---------------------------------------------------------------- rigidez de membrana na análise modal

    /// <summary>
    /// Faixa de placa biapoiada e tracionada (ν = 0): a tração N por unidade de largura sobe a frequência,
    /// ω² = (π/L)²·[D·(π/L)² + N]/(ρ·t) (viga biapoiada com força axial; Clough e Penzien,
    /// Dynamics of Structures, 2ª ed., cap. 18).
    /// </summary>
    [Fact]
    public void Frequencia_de_faixa_tracionada_usa_a_rigidez_de_membrana()
    {
        const double e = 200e6, length = 4.0, width = 0.4, t = 0.02, rho = 7.85, tension = 2000.0;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 40, 1, new PanelProperties(t, Iso(e, 0, rho)) { ThinPlate = true });
        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(Fix(n, ux: true, uy: true, uz: true));
        }

        var pull = new LoadCase("tração");
        foreach (var n in mesh.Edge(1))
        {
            model.AddSupport(Fix(n, uy: true, uz: true));
            pull.Add(new NodalLoad(n, Fx: tension * width / 2));
        }

        var rigidity = e * t * t * t / 12;
        var k = Math.PI / length;
        double Omega(double n) => k * Math.Sqrt((rigidity * k * k + n) / (rho * t));
        var plain = ModalAnalysis.Run(model, 1);
        var stressed = ModalAnalysis.Run(model, 1, new ModalOptions { StiffnessCase = pull });
        _out.WriteLine($"ω sem tração {plain.Modes[0].AngularFrequency:F4} ({Omega(0):F4}); com tração {stressed.Modes[0].AngularFrequency:F4} ({Omega(tension):F4})");
        Near(Omega(0), plain.Modes[0].AngularFrequency, relative: 5e-3);
        Near(Omega(tension), stressed.Modes[0].AngularFrequency, relative: 5e-3);
    }

    // ---------------------------------------------------------------- SAP2000, exemplos de casca

    /// <summary>
    /// SAP2000, Exemplo 2-008: placa quadrada em balanço de 24 × 24 × 1 in, E = 29000 ksi, ν = 0,3, massa de
    /// 7,35·10⁻⁷ k·s²/in³ por área, malha automática. Períodos dos cinco primeiros modos pela tabela 7.7 de Harris e
    /// Crede, Shock and Vibration Handbook, 2ª ed., p. 7-30 (valores independentes do manual): 0,01723; 0,00704;
    /// 0,00281; 0,00219; 0,00193 s. O SAP2000, com malha de 10 × 10 e placa espessa, fica de 1,3% a 5,0% acima.
    /// </summary>
    [Fact]
    public void Sap_2_008_placa_em_balanco_modos_de_vibracao()
    {
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(24, 0, 0), V(24, 24, 0), V(0, 24, 0), 12, 12, new PanelProperties(1.0, Iso(29000, 0.3, 7.35e-7)));
        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(Support.Fixed(n));
        }

        // Só flexão da placa, como na tabela: translações no plano e rotação em torno da normal presas.
        foreach (var n in mesh.Nodes.Where(n => model.GetSupport(n.Id) is null))
        {
            model.AddSupport(Fix(n, ux: true, uy: true, rz: true));
        }

        var modal = ModalAnalysis.Run(model, 5);
        double[] expected = { 0.01723, 0.00704, 0.00281, 0.00219, 0.00193 };
        for (var i = 0; i < 5; i++)
        {
            _out.WriteLine($"modo {i + 1}: T = {modal.Modes[i].Period:F5} s (Harris e Crede {expected[i]:F5})");
            Near(expected[i], modal.Modes[i].Period, relative: i < 3 ? 0.03 : 0.05);
        }
    }

    /// <summary>
    /// SAP2000, Exemplo 2-009: placa de 300 × 300 × 1 in sobre base elástica, com força de 50 kip no centro,
    /// E = 29000 ksi, ν = 0,3, k = 800 k/ft³ (modelo B) e 30 k/ft³ (modelo A). Flecha sob a carga da placa infinita:
    /// w = P/(8·k·l²), l⁴ = D/k (Timoshenko e Woinowsky-Krieger, 2ª ed., eq. 185, p. 275): 0,1782 in e 0,9205 in.
    /// Um quarto da placa, com simetria, e a mesma malha do manual (elementos de 6 in).
    /// </summary>
    [Theory]
    [InlineData(800.0, 0.1782)]
    [InlineData(30.0, 0.9205)]
    public void Sap_2_009_placa_sobre_base_elastica(double modulus, double expected)
    {
        var k = modulus / 1728;
        var model = new StructuralModel();
        var props = new PanelProperties(1.0, Iso(29000, 0.3)) { FoundationModulus = k };
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(150, 0, 0), V(150, 150, 0), V(0, 150, 0), 25, 25, props);
        foreach (var n in mesh.Nodes)
        {
            // Simetria em x = 0 (Rx livre, Ry preso) e em y = 0; membrana presa.
            model.AddSupport(Fix(n, ux: true, uy: true, ry: n.X == 0, rx: n.Y == 0, rz: true));
        }

        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(mesh.Grid[0, 0]!, Fz: -50.0 / 4)));
        var rigidity = 29000.0 / (12 * (1 - 0.09));
        var theory = 50 / (8 * k * Math.Sqrt(rigidity / k));
        Near(expected, theory, relative: 5e-4);
        var w = -r.Displacement(mesh.Grid[0, 0]!.Id).Uz;
        _out.WriteLine($"k = {modulus} k/ft³: w = {w:F4} in (teoria {theory:F4})");
        Near(theory, w, relative: 0.03);
    }

    /// <summary>
    /// SAP2000, Exemplo 2-010: cilindro de raio 60 in, altura 200 in e parede de 1 in sob pressão interna de 1 ksi,
    /// E = 29000 ksi, ν = 0,3, livre para encurtar. Roark e Young, Formulas for Stress and Strain, 5ª ed., tabela 29,
    /// caso 1b: tensão circunferencial p·R/t = 60 ksi, deslocamento radial p·R²/(E·t) = 0,12414 in e encurtamento
    /// ν·p·R·H/(E·t) = 0,12414 in. Um quarto do cilindro, com 12 elementos no quadrante (o 24 × 48 do manual).
    /// </summary>
    [Fact]
    public void Sap_2_010_cilindro_com_pressao_interna()
    {
        const double radius = 60, height = 200, t = 1, e = 29000, nu = 0.3, p = 1;
        const int around = 12, up = 8;
        var model = new StructuralModel();
        var mat = Iso(e, nu);
        var nodes = new Node[around + 1, up + 1];
        var id = 0;
        for (var i = 0; i <= around; i++)
        {
            var angle = Math.PI / 2 * i / around;
            for (var j = 0; j <= up; j++)
            {
                nodes[i, j] = model.AddNode(++id, radius * Math.Cos(angle), radius * Math.Sin(angle), height * j / up);
                var n = nodes[i, j];
                // Simetria nos planos Y = 0 (i = 0) e X = 0 (i = around); base apoiada na vertical.
                var onY0 = i == 0;
                var onX0 = i == around;
                if (onY0 || onX0 || j == 0)
                {
                    model.AddSupport(Fix(n, ux: onX0, uy: onY0, uz: j == 0, rx: onY0, ry: onX0, rz: onY0 || onX0));
                }
            }
        }

        var lc = new LoadCase("pressão");
        var shells = new List<ShellElement>();
        for (var i = 0; i < around; i++)
        {
            for (var j = 0; j < up; j++)
            {
                // Ordem dos nós com a normal para fora.
                var s = model.AddShell(new ShellElement(shells.Count + 1, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], t, mat));
                shells.Add(s);
                Assert.True(Vector3.Dot(s.LocalAxes().Z, s.LocalAxes().Center) > 0);
                lc.Add(new ShellPressure(s, p));
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        var radial = r.Displacement(nodes[0, up / 2].Id).Ux;
        var top = r.Displacement(nodes[0, up].Id).Uz;
        var hoop = r.ShellStress(shells[(around / 2) * up + up / 2].Id).Middle;
        _out.WriteLine($"u radial {radial:F5} (0,12414); Uz topo {top:F5} (−0,12414); σ circunferencial {hoop.Sx:F3} (60)");
        Near(p * radius * radius / (e * t), radial, relative: 0.01);
        Near(-nu * p * radius * height / (e * t), top, relative: 0.01);
        Near(p * radius / t, hoop.Sx, relative: 0.01);
        Near(0, hoop.Sy, absolute: 0.3);
    }

    /// <summary>
    /// SAP2000, Exemplo 2-013: temperatura constante na espessura, na malha irregular do teste da malha
    /// (0,24 × 0,12 × 0,001 in, E = 10⁶ psi, ν = 0,25, α = 5,5·10⁻⁶/°F, ΔT = 100 °F). Livre (modelo A): Ux = α·ΔT·0,24 =
    /// 0,000132 in, Uy = 0,000066 in e tensão nula. Impedido no contorno (modelo B): σ = −E·α·ΔT/(1 − ν) = −733,33 psi
    /// (Cook e Young, Advanced Mechanics of Materials, eq. 1.3.4, p. 9).
    /// </summary>
    [Fact]
    public void Sap_2_013_temperatura_constante_na_espessura()
    {
        const double t = 0.001, e = 1e6, alpha = 5.5e-6, dt = 100;
        (StructuralModel, Node[], LoadCase) Build()
        {
            var model = new StructuralModel();
            var mat = Iso(e, 0.25, alpha: alpha);
            var xy = new[]
            {
                (0.0, 0.0), (0.24, 0.0), (0.24, 0.12), (0.0, 0.12), (0.04, 0.02), (0.18, 0.03), (0.16, 0.08), (0.08, 0.08),
            };
            var n = xy.Select((q, i) => model.AddNode(i + 1, q.Item1, q.Item2, 0)).ToArray();
            var lc = new LoadCase("ΔT");
            var quads = new[] { (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (4, 5, 6, 7) };
            var id = 0;
            foreach (var (a, b, c, d) in quads)
            {
                lc.Add(new ShellTemperature(model.AddShell(new ShellElement(++id, n[a], n[b], n[c], n[d], t, mat)), dt));
            }

            return (model, n, lc);
        }

        var (free, fn, freeCase) = Build();
        free.AddSupport(Support.Fixed(fn[0]));
        var ra = LinearStaticAnalysis.Run(free, freeCase);
        Near(0.000132, ra.Displacement(fn[2].Id).Ux, relative: 1e-9);
        Near(0.000066, ra.Displacement(fn[2].Id).Uy, relative: 1e-9);
        for (var s = 1; s <= 5; s++)
        {
            Assert.True(Math.Abs(ra.ShellStress(s).Middle.Sx) + Math.Abs(ra.ShellStress(s).Middle.Sy) < 1e-6);
        }

        var (held, hn, heldCase) = Build();
        foreach (var n in hn.Take(4))
        {
            held.AddSupport(Support.Fixed(n));
        }

        var rb = LinearStaticAnalysis.Run(held, heldCase);
        for (var s = 1; s <= 5; s++)
        {
            Near(-733.33, rb.ShellStress(s).Middle.Sx, relative: 1e-5);
            Near(-733.33, rb.ShellStress(s).Middle.Sy, relative: 1e-5);
        }
    }

    /// <summary>
    /// SAP2000, Exemplo 2-017: flambagem no plano de um pilar-parede em balanço de 100 in de altura, 12 in de largura
    /// e 1 in de espessura, modelado com cascas e com os deslocamentos fora do plano impedidos. Carga crítica de Euler
    /// Pcr = π²·E·I/(4·L²) (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., eq. 2-4, p. 48), com a redução
    /// pela deformação por cortante 1/(1 + Pcr/(k·G·A)) (idem, cap. 2, efeito da força cortante), que a casca representa.
    /// </summary>
    [Fact]
    public void Sap_2_017_flambagem_no_plano_de_pilar_parede()
    {
        const double e = 29000, nu = 0.3, height = 100, width = 12, t = 1;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(width, 0, 0), V(width, 0, height), V(0, 0, height), 4, 32, new PanelProperties(t, Iso(e, nu)));
        foreach (var n in mesh.Nodes)
        {
            var b = n.Z == 0;
            model.AddSupport(Fix(n, ux: b, uy: true, uz: b, rx: true, ry: b, rz: true));
        }

        var lc = new LoadCase("P = 1");
        var top = mesh.Edge(2);
        for (var i = 0; i < top.Count; i++)
        {
            lc.Add(new NodalLoad(top[i], Fz: -(i == 0 || i == top.Count - 1 ? 0.125 : 0.25)));
        }

        var buckling = BucklingAnalysis.Run(model, lc);
        var euler = Math.PI * Math.PI * e * (t * width * width * width / 12) / (4 * height * height);
        var withShear = euler / (1 + euler / (5.0 / 6 * e / (2 * (1 + nu)) * width * t));
        _out.WriteLine($"Pcr = {buckling.Modes[0].Factor:F2} (Euler {euler:F2}; com cortante {withShear:F2})");
        Near(withShear, buckling.Modes[0].Factor, relative: 0.005);
        Near(euler, buckling.Modes[0].Factor, relative: 0.015);
    }

    // ---------------------------------------------------------------- grandes deslocamentos em casca

    /// <summary>
    /// Faixa em balanço com momento na ponta até a rotação chegar a π (SAP2000, Exemplo 2-019, o 1-029 feito com
    /// cascas): a faixa vira um semicírculo, com deslocamento da ponta 2L/π na direção transversal e −L na do eixo, e
    /// momento π·E·I/L (Roark e Young, Formulas for Stress and Strain, 5ª ed., cap. 7, art. 7.1, eq. 4: 1/ρ = M/EI).
    /// Com 16 elementos o arco é um polígono e o deslocamento transversal fica 0,2% acima, como na barra (63,764).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sap_2_019_faixa_em_balanco_dobrada_em_semicirculo(bool triangles)
    {
        const double e = 29000, length = 100, width = 4, t = 1;
        const int n = 16;
        var model = new StructuralModel();
        var mat = Iso(e, 0);
        var grid = new Node[n + 1, 2];
        var id = 0;
        for (var i = 0; i <= n; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                grid[i, j] = model.AddNode(++id, length * i / n, width * j, 0);
            }
        }

        var shellId = 0;
        for (var i = 0; i < n; i++)
        {
            if (triangles)
            {
                model.AddShell(new ShellElement(++shellId, grid[i, 0], grid[i + 1, 0], grid[i + 1, 1], t, mat));
                model.AddShell(new ShellElement(++shellId, grid[i, 0], grid[i + 1, 1], grid[i, 1], t, mat));
            }
            else
            {
                model.AddShell(new ShellElement(++shellId, grid[i, 0], grid[i + 1, 0], grid[i + 1, 1], grid[i, 1], t, mat));
            }
        }

        model.AddSupport(Support.Fixed(grid[0, 0]));
        model.AddSupport(Support.Fixed(grid[0, 1]));
        // Controle de rotação na ponta: Ry imposto nos dois nós (giro de −π leva a ponta para +Z).
        var lc = new LoadCase("π");
        for (var j = 0; j < 2; j++)
        {
            model.AddSupport(Fix(grid[n, j], ry: true));
            lc.Add(new SupportDisplacement(grid[n, j], Ry: -Math.PI));
        }

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: triangles ? 40 : 16)[^1];
        var tip = last.Displacements[grid[n, 0].Id];
        var moment = last.Reactions[grid[n, 0].Id].My + last.Reactions[grid[n, 1].Id].My;
        var inertia = width * t * t * t / 12;
        _out.WriteLine($"Uz = {tip.Uz:F3} (2L/π = {2 * length / Math.PI:F3}); Ux = {tip.Ux:F3} (−100); M = {moment:F2} ({-Math.PI * e * inertia / length:F2})");
        Near(-length, tip.Ux, relative: triangles ? 5e-3 : 1e-4);
        Near(2 * length / Math.PI, tip.Uz, relative: triangles ? 0.02 : 3e-3);
        Near(-Math.PI * e * inertia / length, moment, relative: triangles ? 0.02 : 1e-4);
        // Flexão pura: sem esforço de membrana, momento constante.
        var first = last.Shells[1];
        Assert.True(Math.Abs(first.Nx) < 1e-6 * e * t);
        if (!triangles)
        {
            Near(Math.PI * e * inertia / length / width, Math.Abs(first.Mx), relative: 1e-4);
        }
    }

    /// <summary>
    /// Painel inclinado só com esforço de membrana (SAP2000, Exemplo 2-018, metade do arco triarticulado do 1-028
    /// feita com cascas): painel de 120 in de projeção e 36 in de altura, seção de 26,5 in², com a borda de cima
    /// levada 12 in para baixo. Estática na posição deformada: N = E·A·(L − L0)/L0 e reação vertical N·24/L = 3497 kip.
    /// </summary>
    [Fact]
    public void Sap_2_018_grandes_deslocamentos_axiais_em_painel_inclinado()
    {
        const double e = 29000, width = 26.5, t = 1;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(120, 0, 36), V(120, width, 36), V(0, width, 0), 2, 1, new PanelProperties(t, Iso(e, 0)));
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Fix(node, ux: true, uy: true, uz: true));
        }

        var lc = new LoadCase("1 ft");
        foreach (var node in mesh.Edge(1))
        {
            model.AddSupport(Fix(node, ux: true, uy: true, uz: true));
            lc.Add(new SupportDisplacement(node, Uz: -12));
        }

        // Nós do meio: só o plano XZ e sem andar em X (no exato o meio vai de (60; 18) a (60; 12)). Solto em X, o painel de
        // 1 in comprimido 2,3% flamba fora do plano (P_cr ≈ 40 kip contra 17 800): GRANDES_EQUILIBRIO_INSTAVEL.
        foreach (var node in mesh.Nodes.Where(node => model.GetSupport(node.Id) is null))
        {
            model.AddSupport(Fix(node, ux: true, uy: true));
        }

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 4)[^1];
        var l0 = Math.Sqrt(120 * 120 + 36 * 36);
        var l = Math.Sqrt(120 * 120 + 24 * 24);
        var axial = e * width * t * (l - l0) / l0;
        var vertical = mesh.Edge(3).Sum(node => last.Reactions[node.Id].Fz);
        _out.WriteLine($"reação vertical {vertical:F1} (estática {-axial * 24 / l:F1}; SAP2000 1-028: 3497)");
        Near(3497, vertical, relative: 2e-4);
        Near(-axial * 24 / l, vertical, relative: 1e-8);
        Near(axial / width, last.Shells[1].Nx, relative: 1e-8);
    }

    /// <summary>
    /// Faixa em balanço com força transversal na ponta, problema-padrão de cascas com não linearidade geométrica
    /// (Sze, Liu e Lo, "Popular benchmark problems for geometric nonlinear analysis of shells", Finite Elements in
    /// Analysis and Design, 2004): L = 10, b = 1, h = 0,1, E = 1,2·10⁶, ν = 0, P = 4. É a elástica com P·L²/EI = 4:
    /// flecha 0,670·L e encurtamento 0,329·L (Mattiasson, "Numerical results from large deflection beam and frame
    /// problems analysed by means of elliptic integrals", IJNME, 1981). Valores de referência: 6,698 e 3,286.
    /// </summary>
    [Fact]
    public void Faixa_em_balanco_com_forca_na_ponta_grandes_deslocamentos()
    {
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(10, 0, 0), V(10, 1, 0), V(0, 1, 0), 16, 1, new PanelProperties(0.1, Iso(1.2e6, 0)));
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Support.Fixed(node));
        }

        var lc = new LoadCase("P");
        foreach (var node in mesh.Edge(1))
        {
            lc.Add(new NodalLoad(node, Fz: 2));
        }

        var steps = LargeDisplacementAnalysis.Run(model, lc, steps: 10);
        var tip = steps[^1].Displacements[mesh.Edge(1)[0].Id];
        _out.WriteLine($"P = 4: W = {tip.Uz:F4} (6,698); −U = {-tip.Ux:F4} (3,286)");
        Near(6.698, tip.Uz, relative: 0.01);
        Near(3.286, -tip.Ux, relative: 0.01);

        // Carga muito pequena: volta ao resultado linear.
        var small = new LoadCase("p");
        foreach (var node in mesh.Edge(1))
        {
            small.Add(new NodalLoad(node, Fz: 2e-6));
        }

        var linear = LinearStaticAnalysis.Run(model, small);
        var tiny = LargeDisplacementAnalysis.Run(model, small, steps: 1)[^1];
        Near(linear.Displacement(mesh.Edge(1)[0].Id).Uz, tiny.Displacements[mesh.Edge(1)[0].Id].Uz, relative: 1e-5);
    }

    /// <summary>
    /// SAP2000, Exemplo 2-014: placa anular (raio interno 3 in, externo 30 in, espessura 1 in) engastada na borda
    /// externa, com gradiente de temperatura de 100 °F/in na espessura (face de baixo mais quente), E = 29000 ksi,
    /// ν = 0,3, α = 6,5·10⁻⁶/°F. Roark e Young, Formulas for Stress and Strain, 5ª ed., tabela 24, caso 8e: flecha e
    /// rotação na borda interna 0,01931 in e 0,00352 rad, momento radial na borda externa 2,181 k·in/in e momento
    /// tangencial na borda interna 4,406 k·in/in. Dados do problema e valores independentes obtidos do manual de
    /// verificação do LARSA 4D (problema L28, que reproduz este exemplo e traz também os resultados do SAP2000:
    /// −8% e −12% na flecha e na rotação com a malha de 9 × 16 e placa espessa).
    /// </summary>
    [Theory]
    [InlineData(9, 16, 0.10)]
    [InlineData(27, 48, 0.02)]
    public void Sap_2_014_gradiente_de_temperatura_em_placa_anular(int radial, int around, double tolerance)
    {
        const double inner = 3, outer = 30, t = 1, e = 29000, nu = 0.3, alpha = 6.5e-6, gradient = 100;
        var model = new StructuralModel();
        var mat = Iso(e, nu, alpha: alpha);
        var nodes = new Node[radial + 1, around];
        var id = 0;
        for (var i = 0; i <= radial; i++)
        {
            var r = inner + (outer - inner) * i / radial;
            for (var j = 0; j < around; j++)
            {
                var angle = 2 * Math.PI * j / around;
                nodes[i, j] = model.AddNode(++id, r * Math.Cos(angle), r * Math.Sin(angle), 0);
                // Borda externa engastada; nos demais nós só a flexão trabalha (membrana presa).
                model.AddSupport(i == radial ? Support.Fixed(nodes[i, j]) : Fix(nodes[i, j], ux: true, uy: true, rz: true));
            }
        }

        var lc = new LoadCase("gradiente");
        var first = new ShellElement[radial];
        var shellId = 0;
        for (var i = 0; i < radial; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var k = (j + 1) % around;
                // x local radial (do nó interno para o externo), z para cima.
                var shell = model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, k], nodes[i, k], t, mat));
                lc.Add(new ShellTemperature(shell, 0, -gradient)); // face −z (de baixo) mais quente
                if (j == 0)
                {
                    first[i] = shell;
                }
            }
        }

        var r0 = LinearStaticAnalysis.Run(model, lc);
        var edge = r0.Displacement(nodes[0, 0].Id);
        // Rotação radial no nó sobre o eixo X: giro em torno de Y.
        var radialMoment = r0.ShellAtNode(first[radial - 1].Id, 1).Mx;
        var tangentialMoment = r0.ShellAtNode(first[0].Id, 0).My;
        _out.WriteLine($"{radial} × {around}: Uz = {edge.Uz:F5} (0,01931); Ry = {edge.Ry:F5} (0,00352); Mr = {radialMoment:F4} (2,181); Mt = {tangentialMoment:F4} (4,406)");
        Near(0.01931, Math.Abs(edge.Uz), relative: tolerance);
        Near(0.00352, Math.Abs(edge.Ry), relative: tolerance * 1.5);
        Near(2.181, Math.Abs(radialMoment), relative: Math.Max(tolerance / 2, 0.01));
        // Momento tangencial na borda livre do furo, onde varia com 1/r²: valor do elemento no nó, que fica 5% acima
        // (o SAP2000 fica entre −9% e +2% e o LARSA entre +3% e +5%, conforme a opção de placa).
        Near(4.406, Math.Abs(tangentialMoment), relative: 0.06);
    }

    /// <summary>
    /// Painel inclinado abatido com força na borda de cima, seguido por comprimento de arco através do salto: meio
    /// arco triarticulado feito com cascas (ν = 0), que trabalha só à membrana. Solução fechada de uma barra:
    /// F(w) = E·A·(L − L0)/L0·(h + w)/L, com A = b·t (Crisfield, vol. 1, cap. 1).
    /// </summary>
    [Fact]
    public void Painel_abatido_passa_do_ponto_limite_por_comprimento_de_arco()
    {
        const double e = 29000, span = 120, rise = 6, width = 1, t = 26.5;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(span, 0, rise), V(span, width, rise), V(0, width, 0), 2, 1, new PanelProperties(t, Iso(e, 0)));
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Fix(node, ux: true, uy: true, uz: true));
        }

        double Load(double w)
        {
            var l0 = Math.Sqrt(span * span + rise * rise);
            var l = Math.Sqrt(span * span + (rise + w) * (rise + w));
            return e * width * t * (l - l0) / l0 * (rise + w) / l;
        }

        var limit = Enumerable.Range(0, 100001).Max(i => -Load(-rise * i / 100000.0));
        var lc = new LoadCase("F");
        foreach (var node in mesh.Edge(1))
        {
            model.AddSupport(Fix(node, ux: true, uy: true));
            lc.Add(new NodalLoad(node, Fz: -limit / 2));
        }

        foreach (var node in mesh.Nodes.Where(node => model.GetSupport(node.Id) is null))
        {
            model.AddSupport(Fix(node, uy: true));
        }

        var top = mesh.Edge(1)[0];
        var steps = LargeDisplacementAnalysis.RunArcLength(model, lc, new ArcLengthOptions
        {
            InitialLoadFactor = 0.25,
            MaxLoadFactor = 1.2,
            MaxSteps = 120,
            MaxGrowth = 1.0,
        });
        foreach (var step in steps)
        {
            Near(Load(step.Displacements[top.Id].Uz), -step.LoadFactor * limit, relative: 1e-6, absolute: 1e-8 * limit);
        }

        var factors = steps.Select(x => x.LoadFactor).ToList();
        _out.WriteLine($"{steps.Count} passos; λ máx antes do salto {factors.Take(factors.IndexOf(factors.Min())).Max():F4}; λ mín {factors.Min():F4}");
        Assert.InRange(factors.Min(), -1.0 - 1e-9, -0.95);
        Assert.True(steps[^1].LoadFactor >= 1.2 && steps[^1].Displacements[top.Id].Uz < -2 * rise);
    }

    /// <summary>
    /// Malha de triângulos em contorno qualquer: placa circular engastada (polígono de 48 lados) com carga uniforme,
    /// w = q·R⁴/(64·D) no centro (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 16), e
    /// trapézio com furo triangular, em que a área da malha é a área do painel.
    /// </summary>
    [Fact]
    public void Malha_de_triangulos_em_contorno_qualquer()
    {
        const double radius = 2.0, t = 0.1, e = 30e6, nu = 0.2, q = 10;
        var model = new StructuralModel();
        var circle = Enumerable.Range(0, 48).Select(i => V(radius * Math.Cos(2 * Math.PI * i / 48), radius * Math.Sin(2 * Math.PI * i / 48), 0)).ToList();
        var mesh = PanelMesher.Polygon(model, circle, 0.2, new PanelProperties(t, Iso(e, nu)), through: new[] { V(0, 0, 0) });
        var polygonArea = 0.5 * 48 * radius * radius * Math.Sin(2 * Math.PI / 48);
        Near(polygonArea, mesh.Shells.Sum(s => s.Area), relative: 1e-9);
        Assert.All(mesh.Shells, s => Assert.True(s.IsTriangle && s.LocalAxes().Z.Z > 0.999));
        var worst = mesh.Shells.Min(s =>
        {
            var p = s.Nodes.Select(n => V(n.X, n.Y, n.Z)).ToArray();
            var longest = new[] { (p[1] - p[0]).Length, (p[2] - p[1]).Length, (p[0] - p[2]).Length }.Max();
            return s.Area / (longest * longest);
        });
        Assert.True(worst > 0.12, $"triângulo muito achatado: área/lado² = {worst:F3}"); // o equilátero tem 0,433

        foreach (var n in mesh.BoundaryNodes)
        {
            model.AddSupport(Support.Fixed(n));
        }

        var lc = new LoadCase("q");
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -q, ShellLoadDirection.GlobalZ));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(q * polygonArea, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
        var centre = model.Nodes.Single(n => Math.Abs(n.X) < 1e-9 && Math.Abs(n.Y) < 1e-9);
        var rigidity = e * t * t * t / (12 * (1 - nu * nu));
        var expected = q * Math.Pow(radius, 4) / (64 * rigidity);
        _out.WriteLine($"{mesh.Shells.Count} triângulos; flecha no centro {-r.Displacement(centre.Id).Uz:E4} (teoria {expected:E4})");
        Near(expected, -r.Displacement(centre.Id).Uz, relative: 0.04);

        // Trapézio com furo triangular.
        var other = new StructuralModel();
        var outline = new[] { V(0, 0, 1), V(8, 0, 1), V(6, 5, 1), V(1, 5, 1) };
        var hole = new[] { V(3, 2, 1), V(5, 2, 1), V(4, 3.5, 1) };
        var trapezoid = PanelMesher.Polygon(other, outline, 0.5, new PanelProperties(t, Iso(e, nu)), new[] { hole });
        Near((8 + 5) / 2.0 * 5 - 0.5 * 2 * 1.5, trapezoid.Shells.Sum(s => s.Area), relative: 1e-9);
        foreach (var vertex in outline.Concat(hole))
        {
            Assert.Contains(trapezoid.BoundaryNodes, n => Math.Abs(n.X - vertex.X) < 1e-9 && Math.Abs(n.Y - vertex.Y) < 1e-9);
        }
    }

    /// <summary>
    /// Malha de contorno qualquer que reaproveita os nós da borda: laje quadrada de 4 m simplesmente apoiada, com
    /// uma barra de borda já dividida em pontos fora do passo da malha (1,3 m e 2,9 m) e um ponto de passagem sobre
    /// outro lado. Os nós existentes entram na divisão dos lados (antes a barra ficava solta da laje e o ponto de
    /// passagem no contorno derrubava a malha) e a flecha no centro é w = 0,00406·q·a⁴/D para ν = 0,3 (Timoshenko e
    /// Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed., art. 30, tabela 8).
    /// </summary>
    [Fact]
    public void Malha_de_contorno_qualquer_reaproveita_nos_da_borda()
    {
        const double a = 4, t = 0.1, e = 30e6, nu = 0.3, q = 10;
        var model = new StructuralModel();
        var concrete = Iso(e, nu);
        var tiny = new Section("borda", 1e-6, 1e-12, 1e-12, 1e-12);
        var edge = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 1.3, 0, 0), model.AddNode(3, 2.9, 0, 0), model.AddNode(4, a, 0, 0) };
        for (var i = 0; i < 3; i++)
        {
            model.AddMember(new Member(i + 1, edge[i], edge[i + 1], tiny, concrete));
        }

        var outline = new[] { V(0, 0, 0), V(a, 0, 0), V(a, a, 0), V(0, a, 0) };
        var mesh = PanelMesher.Polygon(model, outline, 0.25, new PanelProperties(t, concrete), through: new[] { V(a / 2, a / 2, 0), V(a, 1.7, 0) });
        Near(a * a, mesh.Shells.Sum(s => s.Area), relative: 1e-9);
        foreach (var n in edge)
        {
            Assert.Contains(n, mesh.BoundaryNodes);
        }

        Assert.Contains(mesh.BoundaryNodes, n => Math.Abs(n.X - a) < 1e-9 && Math.Abs(n.Y - 1.7) < 1e-9);
        Assert.Equal(6 + 7 + 5, PanelMesher.SplitMembersAtNodes(model).Values.Sum(p => p.Count)); // trechos de 1,3, 1,6 e 1,1 m em até 0,25 m
        Assert.True(model.Members.All(m => mesh.Shells.Any(s => s.Nodes.Contains(m.Start) && s.Nodes.Contains(m.End))));

        foreach (var n in mesh.BoundaryNodes)
        {
            model.AddSupport(Fix(n, ux: n.Id == 1, uy: n.Id == 1 || n.Id == 4, uz: true, rz: n.Id == 1));
        }

        var lc = new LoadCase("q");
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -q, ShellLoadDirection.GlobalZ));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        var centre = model.Nodes.Single(n => Math.Abs(n.X - a / 2) < 1e-9 && Math.Abs(n.Y - a / 2) < 1e-9);
        var expected = 0.00406 * q * Math.Pow(a, 4) / (e * t * t * t / (12 * (1 - nu * nu)));
        _out.WriteLine($"{mesh.Shells.Count} triângulos; flecha no centro {-r.Displacement(centre.Id).Uz:E4} (teoria {expected:E4})");
        // O triângulo com o cortante estabilizado fica um pouco mais flexível que a placa de Kirchhoff da tabela (1,04% nesta
        // malha), nunca abaixo dela.
        Assert.InRange(-r.Displacement(centre.Id).Uz / expected, 0.99, 1.02);

        // Abertura fora do contorno ou sobre outra abertura é recusada antes de criar nós.
        var other = new StructuralModel();
        var hole = new[] { V(1, 1, 0), V(2, 1, 0), V(2, 2, 0) };
        Assert.Throws<ArgumentException>(() => PanelMesher.Polygon(other, outline, 0.5, new PanelProperties(t, concrete), new[] { new[] { V(3, 3, 0), V(5, 3, 0), V(5, 4, 0) } }));
        Assert.Throws<ArgumentException>(() => PanelMesher.Polygon(other, outline, 0.5, new PanelProperties(t, concrete), new[] { hole, new[] { V(1.5, 1.2, 0), V(1.8, 1.2, 0), V(1.8, 1.5, 0) } }));
        Assert.Empty(other.Nodes);
    }

    /// <summary>
    /// Protensão em laje de cascas: faixa biapoiada (ν = 0) com cabo parabólico de flecha f, sem excentricidade nas
    /// ancoragens. Carga equivalente w = 8·P·f/L² para cima (Lin e Burns, Design of Prestressed Concrete Structures,
    /// 3ª ed., cap. 11, método do balanceamento de cargas): contraflecha 5·w·L⁴/(384·E·I), compressão P/A e
    /// momento −P·e no meio do vão, sem reações de apoio (sistema autoequilibrado e estrutura isostática).
    /// </summary>
    [Fact]
    public void Protensao_em_laje_com_cabo_parabolico()
    {
        const double e = 30e6, span = 10, width = 1, t = 0.3, sag = 0.1, force = 1000;
        const int n = 40;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(span, 0, 0), V(span, width, 0), V(0, width, 0), n, 2, new PanelProperties(t, Iso(e, 0)));
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Fix(node, ux: true, uy: node.Y == 0.5, uz: true));
        }

        foreach (var node in mesh.Edge(1))
        {
            model.AddSupport(Fix(node, uy: node.Y == 0.5, uz: true));
        }

        var path = Enumerable.Range(0, n + 1).Select(i => mesh.Grid[i, 1]!).ToList();
        var eccentricities = path.Select(node => -4 * sag * node.X * (span - node.X) / (span * span)).ToList();
        var lc = new LoadCase("protensão");
        var forces = ShellTendonLoads.AddTo(lc, new ShellTendon(path, V(0, 0, 1), eccentricities, force));
        Assert.All(forces, p => Near(force, p)); // sem perdas
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        // Cada apoio (linha de três nós) fica sem reação resultante; o cabo só carrega a linha do meio.
        Near(0, mesh.Edge(3).Sum(node => r.Reaction(node.Id).Fz), absolute: 1e-6 * force);
        Near(0, mesh.Edge(1).Sum(node => r.Reaction(node.Id).Fz), absolute: 1e-6 * force);
        Near(0, mesh.Edge(3).Sum(node => r.Reaction(node.Id).Fx), absolute: 1e-6 * force);

        var inertia = width * t * t * t / 12;
        var camber = 5 * (8 * force * sag / (span * span)) * Math.Pow(span, 4) / (384 * e * inertia);
        var mid = mesh.Grid[n / 2, 1]!;
        _out.WriteLine($"contraflecha {r.Displacement(mid.Id).Uz:E4} (balanceamento de cargas {camber:E4})");
        Near(camber, r.Displacement(mid.Id).Uz, relative: 0.01);
        var middle = r.ShellAtNode(mid.Id);
        Near(-force / width, middle.Nx, relative: 0.02);
        // Momento P·f que traciona a face de cima (negativo na convenção da casca).
        Near(-force * sag / width, middle.Mx, relative: 0.03);

        // Com atrito a força cai ao longo do cabo: desvio total 8·f/L e comprimento L.
        var friction = ShellTendonLoads.AddTo(new LoadCase("atrito"), new ShellTendon(path, V(0, 0, 1), eccentricities, force)
        {
            CurvatureFriction = 0.2, Wobble = 0.002,
        });
        Near(force * Math.Exp(-0.2 * 8 * sag / span - 0.002 * span), friction[^1], relative: 5e-3);
    }

    /// <summary>
    /// Reação por metro numa linha de apoio: laje apoiada em dois lados opostos (ν = 0) com carga uniforme. Cada
    /// apoio recebe q·L/2 por metro em todos os nós, inclusive os de canto.
    /// </summary>
    [Fact]
    public void Reacao_por_metro_em_linha_de_apoio()
    {
        const double span = 5, width = 3, q = 8;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(span, 0, 0), V(span, width, 0), V(0, width, 0), 10, 6, new PanelProperties(0.15, Iso(30e6, 0)));
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Fix(node, ux: true, uy: node.Y == 0, uz: true));
        }

        foreach (var node in mesh.Edge(1))
        {
            model.AddSupport(Fix(node, uy: node.Y == 0, uz: true));
        }

        var lc = new LoadCase("q");
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, -q, ShellLoadDirection.GlobalZ));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var line = r.LineReactions(mesh.Edge(3));
        Assert.Equal(7, line.Count);
        Assert.All(line, x => Near(q * span / 2, x.Fz, relative: 1e-6));
        Assert.Throws<ArgumentException>(() => r.LineReactions(mesh.Edge(0)));
    }

    /// <summary>
    /// A mesma faixa em balanço de Sze, Liu e Lo com malha de 26 × 4 (mais de 600 incógnitas), que passa pela
    /// solução esparsa com a parte simétrica da tangente: o estado convergido é o mesmo (6,698 e 3,286).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_em_casca_com_solucao_esparsa()
    {
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(10, 0, 0), V(10, 1, 0), V(0, 1, 0), 26, 4, new PanelProperties(0.1, Iso(1.2e6, 0)));
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Support.Fixed(node));
        }

        var lc = new LoadCase("P");
        var tipNodes = mesh.Edge(1);
        for (var i = 0; i < tipNodes.Count; i++)
        {
            lc.Add(new NodalLoad(tipNodes[i], Fz: 4.0 / 4 * (i == 0 || i == tipNodes.Count - 1 ? 0.5 : 1.0)));
        }

        Assert.True(6 * (model.Nodes.Count - 5) > 600);
        var steps = LargeDisplacementAnalysis.Run(model, lc, steps: 5);
        var tip = steps[^1].Displacements[tipNodes[2].Id];
        _out.WriteLine($"W = {tip.Uz:F4} (6,698); −U = {-tip.Ux:F4} (3,286); iterações por passo: {string.Join(", ", steps.Select(x => x.Iterations))}");
        Near(6.698, tip.Uz, relative: 0.01);
        Near(3.286, -tip.Ux, relative: 0.01);
    }

    /// <summary>
    /// Espessura de flexão diferente da de membrana (laje nervurada por rigidez equivalente): faixa em balanço
    /// (ν = 0) com força axial e transversal na ponta. O alongamento segue E·b·t e a flecha segue E·b·tf³/12, com a
    /// parcela de cortante em tf.
    /// </summary>
    [Fact]
    public void Espessura_de_flexao_diferente_da_de_membrana()
    {
        const double e = 30e6, length = 3, width = 1, t = 0.08, bending = 0.22, axial = 50, p = 4;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(length, 0, 0), V(length, width, 0), V(0, width, 0), 24, 2,
            new PanelProperties(t, Iso(e, 0)) { BendingThickness = bending });
        foreach (var node in mesh.Edge(3))
        {
            model.AddSupport(Support.Fixed(node));
        }

        var lc = new LoadCase("ponta");
        double[] share = { 0.25, 0.5, 0.25 };
        var tip = mesh.Edge(1);
        for (var i = 0; i < 3; i++)
        {
            lc.Add(new NodalLoad(tip[i], Fx: axial * share[i], Fz: -p * share[i]));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var d = r.Displacement(tip[1].Id);
        Near(axial * length / (e * width * t), d.Ux, relative: 1e-6);
        var inertia = width * Math.Pow(bending, 3) / 12;
        Near(p * Math.Pow(length, 3) / (3 * e * inertia) + p * length / (5.0 / 6 * e / 2 * width * bending), -d.Uz, relative: 5e-3);
        Assert.Contains("bendingThickness", Reacao.Core.IO.ModelFile.ToJson(model));
    }

    /// <summary>
    /// SAP2000, Exemplo 2-012 (placa anular: flexão com cortante transversal). Raio interno 1,4 in (apoiado), externo
    /// 2,0 in (livre), espessura 0,5 in, E = 18·10⁶ psi, ν = 0,3, carga em linha de 800 lb/in no raio 1,8 in, malha de
    /// 6 × 96. Solução independente (Roark e Young, Formulas for Stress and Strain, 5ª ed., 1975, p. 376): flecha na
    /// borda externa de −0,00521 in só de flexão e −0,00534 in com a parcela de cortante (−0,000125 in). SAP2000:
    /// −0,00522 (placa fina), −0,00534 (espessa) e −0,00521 (espessa com a rigidez ao cortante multiplicada por 1000).
    /// Dados da ficha do exemplo, reunidos pelo João em planilha.
    /// </summary>
    [Theory]
    [InlineData(true, -0.00521, 0.005)]
    [InlineData(false, -0.00534, 0.005)]
    public void Sap_2_012_placa_anular_com_cortante_transversal(bool thin, double expected, double tolerance)
    {
        const double inner = 1.4, outer = 2.0, t = 0.5, e = 18e6, nu = 0.3, line = 800, loadRadius = 1.8;
        const int radial = 6, around = 96;
        var model = new StructuralModel();
        var mat = Iso(e, nu);
        var nodes = new Node[radial + 1, around];
        var lc = new LoadCase("anel");
        var id = 0;
        for (var i = 0; i <= radial; i++)
        {
            var r = inner + (outer - inner) * i / radial;
            for (var j = 0; j < around; j++)
            {
                var angle = 2 * Math.PI * j / around;
                nodes[i, j] = model.AddNode(++id, r * Math.Cos(angle), r * Math.Sin(angle), 0);
                model.AddSupport(Fix(nodes[i, j], ux: true, uy: true, uz: i == 0, rz: true));
                if (Math.Abs(r - loadRadius) < 1e-9)
                {
                    lc.Add(new NodalLoad(nodes[i, j], Fz: -line * 2 * Math.PI * loadRadius / around));
                }
            }
        }

        var shellId = 0;
        for (var i = 0; i < radial; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var k = (j + 1) % around;
                model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, k], nodes[i, k], t, mat) { ThinPlate = thin });
            }
        }

        var uz = LinearStaticAnalysis.Run(model, lc).Displacement(nodes[radial, 0].Id).Uz;
        _out.WriteLine($"placa {(thin ? "fina" : "espessa")}: Uz na borda = {uz:F6} in (Roark {expected:F5})");
        Near(expected, uz, relative: tolerance);
    }

    /// <summary>
    /// SAP2000, Exemplo 2-015 (placa circular ortotrópica): raio 48 in, espessura 2 in, engastada, pressão de
    /// 0,2 ksi; Ex = 30 000 ksi, Ey = 15 000 ksi, νx = 0,4, νy = 0,2, G = 6600 ksi, direção 1 do material no X global.
    /// Solução independente (Ugural, Stresses in Plates and Shells, 1981, cap. 6; Timoshenko e Woinowsky-Krieger,
    /// Theory of Plates and Shells, 2ª ed., cap. 11): w0 = q·a⁴/(24·Dx + 16·H + 24·Dy), H = Dxy + 2·Gxy, o que dá
    /// −1,069 in no centro; momentos na borda −80,71 e −16,14 k·in/in no ponto sobre o eixo X e −16,14 e −40,35 no
    /// ponto sobre o eixo Y. SAP2000 (placa fina, 8 × 16): −1,077; −81,54; −16,20; −15,94; −39,70. Dados da ficha
    /// do exemplo (revisão 8), reunidos pelo João em planilha.
    /// </summary>
    [Theory]
    [InlineData(8, 16, 0.02, 0.17)]
    [InlineData(16, 32, 0.006, 0.05)]
    public void Sap_2_015_placa_circular_ortotropica(int radial, int around, double deflectionTolerance, double momentTolerance)
    {
        const double radius = 48, t = 2, q = 0.2, ex = 30000, ey = 15000, nux = 0.4, nuy = 0.2, g = 6600;
        var model = new StructuralModel();
        var mat = Iso(ex, 0.3);
        var orthotropy = new OrthotropicMaterial(ex, ey, nux, g, g, g);
        var center = model.AddNode(1, 0, 0, 0);
        model.AddSupport(Fix(center, ux: true, uy: true, rz: true));
        var nodes = new Node[radial + 1, around];
        var id = 1;
        for (var i = 1; i <= radial; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var angle = 2 * Math.PI * j / around;
                var r = radius * i / radial;
                nodes[i, j] = model.AddNode(++id, r * Math.Cos(angle), r * Math.Sin(angle), 0);
                model.AddSupport(i == radial ? Support.Fixed(nodes[i, j]) : Fix(nodes[i, j], ux: true, uy: true, rz: true));
            }
        }

        var lc = new LoadCase("pressão");
        var shellId = 0;
        void Add(ShellElement shell)
        {
            model.AddShell(shell);
            lc.Add(new ShellPressure(shell, -q));
        }

        for (var j = 0; j < around; j++)
        {
            var k = (j + 1) % around;
            Add(new ShellElement(++shellId, center, nodes[1, j], nodes[1, k], t, mat)
            {
                ThinPlate = true, Orthotropy = orthotropy, MaterialDirection = V(1, 0, 0),
            });
            for (var i = 1; i < radial; i++)
            {
                Add(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, k], nodes[i, k], t, mat)
                {
                    ThinPlate = true, Orthotropy = orthotropy, MaterialDirection = V(1, 0, 0),
                });
            }
        }

        var result = LinearStaticAnalysis.Run(model, lc);
        var factor = 12 * (1 - nux * nuy);
        double dx = ex * t * t * t / factor, dy = ey * t * t * t / factor, dxy = nuy * dx, gxy = g * t * t * t / 12;
        var w0 = q * Math.Pow(radius, 4) / (24 * dx + 16 * (dxy + 2 * gxy) + 24 * dy);
        var curvature = 8 * w0 / (radius * radius);
        var a = result.ShellAtNode(nodes[radial, 0].Id);
        var b = result.ShellAtNode(nodes[radial, around / 4].Id);
        var a2 = result.ShellAverageAtNode(nodes[radial, 0].Id);
        var b2 = result.ShellAverageAtNode(nodes[radial, around / 4].Id);
        _out.WriteLine($"média dos elementos no nó: A {a2.Mx:F2}, {a2.My:F2}; B {b2.Mx:F2}, {b2.My:F2}");
        _out.WriteLine(
            $"{radial} × {around}: Uz = {result.Displacement(1).Uz:F4} (−{w0:F4}); A: M11 = {a.Mx:F2} (−{dx * curvature:F2}), M22 = {a.My:F2} (−{dxy * curvature:F2}); " +
            $"B: M11 = {b.Mx:F2} (−{dxy * curvature:F2}), M22 = {b.My:F2} (−{dy * curvature:F2})");
        Near(1.069, w0, relative: 5e-4);
        Near(80.71, dx * curvature, relative: 5e-4);
        Near(40.35, dy * curvature, relative: 5e-4);
        Near(-w0, result.Displacement(1).Uz, relative: deflectionTolerance);
        Near(-dx * curvature, a.Mx, relative: momentTolerance);
        Near(-dxy * curvature, a.My, relative: momentTolerance);
        Near(-dxy * curvature, b.Mx, relative: momentTolerance);
        Near(-dy * curvature, b.My, relative: momentTolerance);
    }

    /// <summary>
    /// SAP2000, Exemplo 2-020 (protensão aplicada a objetos de área): a viga do Exemplo 1-009 (vão de 360 in, seção de
    /// 18 × 30 in, E = 3600 ksi, ν = 0,2) modelada com cascas no próprio plano, malha de 4 × 10; cabo parabólico com
    /// excentricidades de +10, −10 e +3 in, 220 kip pela esquerda, μ = 0,15, k = 0,0001/in e 4,6 kip de perda por
    /// encurtamento elástico. Cálculo independente do exemplo (carga equivalente uniforme e carga unitária; Cook e
    /// Young, Advanced Mechanics of Materials, 1985, p. 244): flecha de 0,16564 in e tensões médias de +0,3681 ksi em
    /// cima e −1,1163 ksi embaixo, no meio do vão. SAP2000 com a protensão por cargas: 0,16485; 0,3707; −1,1297.
    /// Dados da ficha do exemplo (revisões 7 e 20), reunidos pelo João em planilha.
    /// </summary>
    [Fact]
    public void Sap_2_020_protensao_em_objetos_de_area()
    {
        const double span = 360, height = 30, width = 18;
        const int nx = 10, nz = 4;
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(span, 0, 0), V(span, 0, height), V(0, 0, height), nx, nz, new PanelProperties(width, Iso(3600, 0.2)));
        foreach (var node in model.Nodes)
        {
            var axis = Math.Abs(node.Z - height / 2) < 1e-9;
            model.AddSupport(Fix(node, ux: axis && node.X == 0, uy: true, uz: axis && (node.X == 0 || Math.Abs(node.X - span) < 1e-9), rx: true, rz: true));
        }

        var path = Enumerable.Range(0, nx + 1).Select(i => mesh.Grid[i, nz / 2]!).ToList();
        var columns = Enumerable.Range(0, nx + 1)
            .Select(i => (IReadOnlyList<Node>)Enumerable.Range(0, nz + 1).Select(j => mesh.Grid[i, j]!).ToList())
            .ToList();
        var eccentricities = path.Select(node =>
        {
            var s = node.X / span;
            return 10 * 2 * (s - 0.5) * (s - 1) + 10 * 4 * s * (s - 1) + 3 * 2 * s * (s - 0.5);
        }).ToList();
        var lc = new LoadCase("protensão");
        var forces = ShellTendonLoads.AddTo(lc, new ShellTendon(path, V(0, 0, 1), eccentricities, 220)
        {
            CurvatureFriction = 0.15, Wobble = 0.0001, OtherLosses = 4.6 / 220, Columns = columns,
        });
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied(1e-7));
        var uz = r.Displacement(mesh.Grid[nx / 2, nz / 2]!.Id).Uz;
        // "S11 médio" do exemplo: média dos valores dos elementos no nó (a recuperação por trechos alisaria a borda).
        var top = r.ShellAverageAtNode(mesh.Grid[nx / 2, nz]!.Id).Nx / width;
        var bottom = r.ShellAverageAtNode(mesh.Grid[nx / 2, 0]!.Id).Nx / width;
        _out.WriteLine($"força no cabo de {forces[0]:F1} a {forces[^1]:F1} kip; Uz = {uz:F5} (0,16564; SAP 0,16485); S11 em cima {top:F4} (0,3681; SAP 0,3707); embaixo {bottom:F4} (−1,1163; SAP −1,1297)");
        Near(0.16564, uz, relative: 0.01);
        Near(0.16485, uz, relative: 1e-3);
        Near(0.3681, top, relative: 0.03);
        Near(-1.1163, bottom, relative: 0.01);
    }

    /// <summary>
    /// Pressão seguidora: anel fino (faixa de casca, ν = 0) com pressão interna que acompanha a superfície. O esforço
    /// circunferencial equilibra a pressão no raio deformado, N = p·r, e com N = E·t·(r − R)/R resulta
    /// r = R/(1 − p·R/(E·t)). Com a pressão de direção e área fixas (carga morta), N = p·R e r = R·(1 + p·R/(E·t))
    /// (equilíbrio do anel na posição deformada; Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 7, anel
    /// sob pressão que permanece normal).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pressao_seguidora_em_anel(bool follower)
    {
        const double radius = 2, t = 0.01, e = 1e6, width = 0.2, ratio = 0.2;
        const int n = 24;
        var p = ratio * e * t / radius;
        var model = new StructuralModel();
        var mat = Iso(e, 0);
        var nodes = new Node[n + 1, 2];
        var id = 0;
        for (var i = 0; i <= n; i++)
        {
            var angle = Math.PI / 2 * i / n;
            for (var j = 0; j < 2; j++)
            {
                nodes[i, j] = model.AddNode(++id, radius * Math.Cos(angle), radius * Math.Sin(angle), width * j);
                // Quarto de anel com simetria; sem giros e sem movimento ao longo do eixo (só membrana).
                model.AddSupport(Fix(nodes[i, j], ux: i == n, uy: i == 0, uz: true, rx: true, ry: true, rz: true));
            }
        }

        var lc = new LoadCase("pressão");
        for (var i = 0; i < n; i++)
        {
            var shell = model.AddShell(new ShellElement(i + 1, nodes[i, 0], nodes[i + 1, 0], nodes[i + 1, 1], nodes[i, 1], t, mat));
            var (_, _, normal, center) = shell.LocalAxes();
            var outward = Vector3.Dot(normal, center) > 0 ? 1.0 : -1.0;
            lc.Add(new ShellPressure(shell, outward * p) { Follower = follower });
        }

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 6)[^1];
        var r = radius + last.Displacements[nodes[0, 0].Id].Ux;
        // O polígono de 24 lados por quadrante tem o apótema 0,05% menor que o raio.
        var expected = follower ? radius / (1 - ratio) : radius * (1 + ratio);
        _out.WriteLine($"anel com pressão {(follower ? "seguidora" : "de direção fixa")}: r = {r:F5} (teoria {expected:F5})");
        Near(expected, r, relative: 1e-3);
        Near(r, radius + last.Displacements[nodes[n, 0].Id].Uy, relative: 1e-9);
    }
    /// <summary>
    /// Cortante através do perímetro de controle (punção). Laje quadrada de 6 m × 6 m, 0,20 m, apoiada nas bordas e num
    /// pilar pontual no centro, 10 kPa. Pelo equilíbrio da região dentro de um contorno quadrado em volta do pilar, a
    /// força que atravessa o contorno é a reação do pilar menos a carga dentro dele. Contornos a 0,6, 0,9 e 1,5 m do
    /// pilar com malhas de 24, 36 e 60 divisões: erro abaixo de 0,5%, e o resultado praticamente não muda com a malha
    /// (com 12 divisões, elementos de 0,5 m, o erro chega a 6%). O cortante máximo junto ao pilar, ao contrário,
    /// cresce com o refino (singularidade do apoio pontual).
    /// </summary>
    [Fact]
    public void Cortante_no_perimetro_de_controle_da_puncao()
    {
        var nearColumn = new List<double>();
        foreach (var divisions in new[] { 24, 36, 60 })
        {
            var model = new StructuralModel();
            var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(6, 0, 0), V(6, 6, 0), V(0, 6, 0), divisions, divisions,
                new PanelProperties(0.2, Iso(30e6, 0.2)) { ThinPlate = true });
            foreach (var n in mesh.Nodes)
            {
                var edge = n.X < 1e-9 || n.Y < 1e-9 || n.X > 6 - 1e-9 || n.Y > 6 - 1e-9;
                var column = Math.Abs(n.X - 3) < 1e-9 && Math.Abs(n.Y - 3) < 1e-9;
                if (edge || column)
                {
                    model.AddSupport(new Support(n, new[] { edge, edge, true, false, false, edge }));
                }
            }

            var lc = new LoadCase("q");
            foreach (var shell in mesh.Shells)
            {
                lc.Add(new ShellPressure(shell, -10, ShellLoadDirection.GlobalZ));
            }

            var r = LinearStaticAnalysis.Run(model, lc);
            var columnNode = mesh.Nodes.First(n => Math.Abs(n.X - 3) < 1e-9 && Math.Abs(n.Y - 3) < 1e-9);
            var reaction = r.Reaction(columnNode.Id).Fz;
            foreach (var h in new[] { 0.6, 0.9, 1.5 })
            {
                var square = new[] { V(3 - h, 3 - h, 0), V(3 + h, 3 - h, 0), V(3 + h, 3 + h, 0), V(3 - h, 3 + h, 0) };
                var (total, _, length) = r.ShearAcrossPerimeter(square, 0.02);
                var expected = reaction - 10 * 4 * h * h;
                _out.WriteLine($"{divisions} divisões, contorno a {h} m: {Math.Abs(total):F2} kN (equilíbrio {expected:F2}), perímetro {length:F2} m");
                Assert.True(Math.Abs(Math.Abs(total) - expected) < 0.005 * expected, $"Contorno a {h} m: {total} contra {expected}.");
            }

            nearColumn.Add(mesh.Shells.Where(e => e.Nodes.Contains(columnNode)).Max(e => Math.Sqrt(r.Shell(e.Id).Qx * r.Shell(e.Id).Qx + r.Shell(e.Id).Qy * r.Shell(e.Id).Qy)));
        }

        _out.WriteLine($"cortante junto ao pilar: {string.Join(" / ", nearColumn.Select(q => q.ToString("F1")))} kN/m");
        Assert.True(nearColumn[2] > 1.3 * nearColumn[0]);
    }
}
