using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Regressões dos achados da auditoria técnica parcial de 02/12/2026 (análise estática do código). Cada teste diz o
/// achado e, quando há número, a solução fechada que confere a correção.
/// </summary>
public class AuditTests
{
    private readonly ITestOutputHelper _out;

    public AuditTests(ITestOutputHelper output) => _out = output;

    private static Material Iso(double e, double nu) => new("isotrópico", e, 0, e / (2 * (1 + nu)));

    private static bool HasError(IEnumerable<ModelIssue> issues, string code) =>
        issues.Any(i => i.Severity == IssueSeverity.Error && i.Code == code);

    /// <summary>
    /// Achado 03: material auxético (ν negativo) é admissível no isótropo, −1 &lt; ν &lt; 0,5. Bloco de sólidos com
    /// ν = −0,3 em tração uniaxial σ: alonga σ/E e, ao contrário do usual, engorda ν·σ/E de lado (Timoshenko e
    /// Goodier, Theory of Elasticity, 3ª ed., seção 3). ν = 0,5, acima dele e NaN continuam recusados (ν ≤ −1 já
    /// dá G negativo ou infinito).
    /// </summary>
    [Fact]
    public void Achado03_Poisson_negativo_admissivel()
    {
        const double e = 200e6, nu = -0.3, sigma = 1000, length = 1, side = 0.2;
        var model = new StructuralModel();
        SolidMesher.Box(model, new Vector3(0, 0, 0), new Vector3(length, side, side), 2, 1, 1, Iso(e, nu), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes.Where(n => n.X < 1e-9))
        {
            model.AddSupport(new Support(n, new[] { true, n.Y < 1e-9, n.Z < 1e-9, false, false, false }));
        }

        var face = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var lc = new LoadCase("T");
        foreach (var n in face)
        {
            lc.Add(new NodalLoad(n, Fx: sigma * side * side / face.Length));
        }

        Assert.DoesNotContain(model.Validate(), i => i.Severity == IssueSeverity.Error);
        var r = LinearStaticAnalysis.Run(model, lc);
        var corner = face.First(n => n.Y > side - 1e-9 && n.Z > side - 1e-9);
        Near(sigma * length / e, r.Displacement(corner.Id).Ux, relative: 1e-9);
        Near(-nu * sigma / e * side, r.Displacement(corner.Id).Uy, relative: 1e-9);
        Near(-nu * sigma / e * side, r.Displacement(corner.Id).Uz, relative: 1e-9);

        foreach (var (candidate, accepted) in new[] { (-0.99, true), (0.499, true), (0.5, false), (0.6, false), (double.NaN, false) })
        {
            var other = new StructuralModel();
            SolidMesher.Box(other, new Vector3(0, 0, 0), new Vector3(1, 1, 1), 1, 1, 1,
                new Material("m", e, 0, double.IsNaN(candidate) ? double.NaN : e / (2 * (1 + candidate))), SolidMeshType.Hexahedra);
            other.AddSupport(Support.Pinned(other.Nodes.First()));
            Assert.True(accepted != HasError(other.Validate(), "SOLIDO_INVALIDO"), $"ν = {candidate}");
        }
    }

    /// <summary>
    /// Achado 04: na 2ª ordem, a perda de rigidez guarda a exceção do mecanismo (nó e grau) e diz o que pode ser.
    /// Pilar em balanço com compressão de 1,5·Pcr (Pcr = π²·EI/(4·L²), Timoshenko e Gere, Theory of Elastic
    /// Stability, seção 2.1).
    /// </summary>
    [Fact]
    public void Achado04_segunda_ordem_preserva_o_mecanismo()
    {
        const double l = 4;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, l);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        var pcr = Math.PI * Math.PI * EI / (4 * l * l);
        var lc = new LoadCase("P").Add(new NodalLoad(b, Fx: 1e-3 * pcr, Fz: -1.5 * pcr));
        var error = Record.Exception(() => PDeltaAnalysis.Run(model, lc));
        _out.WriteLine(error?.Message ?? "sem erro");
        Assert.NotNull(error);
        Assert.Contains("perdeu a rigidez", error!.Message);
        Assert.IsType<MechanismException>(error.InnerException);
        Assert.Contains("carga crítica", error.Message);
    }

    /// <summary>
    /// Achado 05: hexaedro com volume positivo e jacobiano negativo num canto (um nó de cima empurrado para além do
    /// plano da base) é recusado; o cubo e um hexaedro distorcido mas válido passam. Tetraedro de 10 nós com um nó de
    /// meio de aresta deslocado além de 1/4 da aresta (jacobiano nulo no vértice, Cook, Malkus e Plesha, seção 6.6)
    /// também é recusado.
    /// </summary>
    [Fact]
    public void Achado05_jacobiano_dos_solidos_em_todos_os_pontos()
    {
        var m = Iso(30e6, 0.2);
        SolidElement Hex(params (double X, double Y, double Z)[] p)
        {
            var nodes = p.Select((q, i) => new Node(i + 1, q.X, q.Y, q.Z)).ToArray();
            return new SolidElement(1, nodes, m);
        }

        var cube = Hex((0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1));
        Near(1, cube.MinimumJacobianRatio(), relative: 1e-12);
        var skewed = Hex((0, 0, 0), (1, 0, 0), (1.3, 1, 0), (0, 1, 0), (0.2, 0, 1), (1, 0, 1), (1, 1.2, 1), (0, 1, 1));
        Assert.True(skewed.MinimumJacobianRatio() > 0.1);
        // Nó 7 (de cima) descido abaixo da base: volume ainda positivo, canto invertido.
        var inverted = Hex((0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, -0.6), (0, 1, 1));
        _out.WriteLine($"hexaedro invertido: volume {inverted.Volume:F3}, razão mínima {inverted.MinimumJacobianRatio():F3}");
        Assert.True(inverted.Volume > 0);
        Assert.True(inverted.MinimumJacobianRatio() <= 0);

        Node N(int id, double x, double y, double z) => new(id, x, y, z);
        SolidElement Tet10(double shift) => new(2, new[]
        {
            N(1, 0, 0, 0), N(2, 1, 0, 0), N(3, 0, 1, 0), N(4, 0, 0, 1),
            N(5, 0.5 - shift, 0, 0), N(6, 0.5, 0.5, 0), N(7, 0, 0.5, 0), N(8, 0, 0, 0.5), N(9, 0.5, 0, 0.5), N(10, 0, 0.5, 0.5),
        }, m);
        Near(1, Tet10(0).MinimumJacobianRatio(), relative: 1e-12);
        Assert.True(Tet10(0.2).MinimumJacobianRatio() > 0);
        Assert.True(Tet10(0.3).MinimumJacobianRatio() <= 0, "nó de meio de aresta além do quarto da aresta deveria ser recusado");

        foreach (var (solid, bad) in new[] { (cube, false), (inverted, true) })
        {
            var model = new StructuralModel();
            foreach (var n in solid.Nodes)
            {
                model.AddNode(n.Id, n.X, n.Y, n.Z);
            }

            model.AddSolid(new SolidElement(1, solid.Nodes.Select(n => model.GetNode(n.Id)).ToArray(), m));
            model.AddSupport(Support.Pinned(model.GetNode(1)));
            Assert.Equal(bad, HasError(model.Validate(), "SOLIDO_INVALIDO"));
        }
    }

    /// <summary>
    /// Achado 06: quadrilátero de casca com área positiva e um canto reentrante (côncavo, "ponta de flecha") tem
    /// det J negativo perto desse canto e é recusado; o quadrado e um trapézio passam.
    /// </summary>
    [Fact]
    public void Achado06_jacobiano_das_cascas_nos_cantos()
    {
        ShellElement Quad(params (double X, double Y)[] p)
        {
            var model = new StructuralModel();
            var nodes = p.Select((q, i) => model.AddNode(i + 1, q.X, q.Y, 0)).ToArray();
            return new ShellElement(1, nodes[0], nodes[1], nodes[2], nodes[3], 0.1, Iso(30e6, 0.2));
        }

        Near(1, Quad((0, 0), (1, 0), (1, 1), (0, 1)).MinimumJacobianRatio(), relative: 1e-12);
        Assert.True(Quad((0, 0), (2, 0), (1.5, 1), (0.5, 1)).MinimumJacobianRatio() > 0.3);
        var dart = Quad((0, 0), (2, 0), (0.6, 0.4), (0, 2));
        _out.WriteLine($"quadrilátero côncavo: área {dart.Area:F3}, razão mínima {dart.MinimumJacobianRatio():F3}");
        Assert.True(dart.Area > 0);
        Assert.True(dart.MinimumJacobianRatio() <= 0);

        var model2 = new StructuralModel();
        var n = new[] { (0.0, 0.0), (2.0, 0.0), (0.6, 0.4), (0.0, 2.0) }.Select((q, i) => model2.AddNode(i + 1, q.Item1, q.Item2, 0)).ToArray();
        model2.AddShell(new ShellElement(1, n[0], n[1], n[2], n[3], 0.1, Iso(30e6, 0.2)));
        model2.AddSupport(Support.Fixed(n[0]));
        Assert.True(HasError(model2.Validate(), "CASCA_INVALIDA"));
    }

    /// <summary>Achados 07 a 10: duração múltipla do passo, funções do tempo e espectros conferidos, amortecimento não negativo.</summary>
    [Fact]
    public void Achados07a10_entradas_da_dinamica()
    {
        Assert.Throws<ArgumentException>(() => new TimeFunction(Array.Empty<double>(), Array.Empty<double>()));
        Assert.Throws<ArgumentException>(() => new TimeFunction(new[] { 0.0, 1 }, new[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => new TimeFunction(new[] { 0.0, 1, 1 }, new[] { 1.0, 2, 3 }));
        Assert.Throws<ArgumentException>(() => new TimeFunction(new[] { 0.0, 2, 1 }, new[] { 1.0, 2, 3 }));
        Assert.Throws<ArgumentException>(() => new TimeFunction(new[] { 0.0, 1 }, new[] { 1.0, double.NaN }));
        Assert.Throws<ArgumentException>(() => new TimeFunction(new[] { 0.0, double.PositiveInfinity }, new[] { 1.0, 2 }));
        var f = new TimeFunction(new[] { 0.0, 1, 3 }, new[] { 0.0, 2, -2 });
        Near(1, f.At(0.5));
        Near(0, f.At(2));
        Near(0, f.At(3.5));

        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(Array.Empty<double>(), Array.Empty<double>()));
        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(new[] { 0.0, 1 }, new[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(new[] { 0.5, 0.5 }, new[] { 1.0, 2 }));
        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(new[] { 1.0, 0.5 }, new[] { 1.0, 2 }));
        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(new[] { -0.1, 0.5 }, new[] { 1.0, 2 }));
        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(new[] { 0.0, 0.5 }, new[] { 1.0, double.NaN }));
        Assert.Throws<ArgumentException>(() => new ResponseSpectrum(new[] { 0.0, 0.5 }, new[] { 1.0, 2 }, double.PositiveInfinity));
        var s = new ResponseSpectrum(new[] { 0.1, 0.5, 2 }, new[] { 2.0, 4, 1 }, 9.81);
        Near(2 * 9.81, s.At(0));
        Near(3 * 9.81, s.At(0.3));
        Near(9.81, s.At(5));

        const double l = 3, mass = 2.5;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerX(b));
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, mass) } };
        var lc = new LoadCase("F").Add(new NodalLoad(b, Fz: 1));
        var load = new TimeFunction(new[] { 0.0, 20 }, new[] { 1.0, 1 });
        var modal = ModalAnalysis.Run(model, 1, masses);
        var ok = new TimeHistoryOptions { TimeStep = 0.25, Duration = 10, Load = lc, LoadFunction = load };
        Assert.Equal(41, TimeHistoryAnalysis.RunModal(modal, ok).Times.Count);
        var notMultiple = ok with { TimeStep = 0.3 };
        Assert.Throws<ArgumentException>(() => TimeHistoryAnalysis.RunModal(modal, notMultiple));
        Assert.Throws<ArgumentException>(() => TimeHistoryAnalysis.RunDirect(model, notMultiple, masses));
        var negative = ok with { MassProportional = -0.5 };
        Assert.Throws<ArgumentException>(() => TimeHistoryAnalysis.RunModal(modal, negative));
        Assert.Throws<ArgumentException>(() => TimeHistoryAnalysis.RunDirect(model, negative, masses));
        Assert.Throws<ArgumentException>(() => TimeHistoryAnalysis.RunModal(modal, ok with { ModalDamping = -0.02 }));
    }

    /// <summary>Achado 11: NaN e ±∞ em qualquer número das cargas são recusados na validação, antes da montagem.</summary>
    [Fact]
    public void Achado11_cargas_nao_finitas_recusadas()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 3, 0);
        var m = model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        var cases = new[]
        {
            new LoadCase("nodal").Add(new NodalLoad(b, Fz: double.NaN)),
            new LoadCase("uniforme").Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, double.PositiveInfinity)),
            new LoadCase("concentrada").Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -10, double.NaN)),
            new LoadCase("temperatura").Add(new MemberTemperatureLoad(m, double.NegativeInfinity)),
            new LoadCase("peso") { SelfWeightFactor = double.NaN },
        };
        foreach (var lc in cases)
        {
            var issues = ModelValidator.ValidateLoadCase(model, lc);
            _out.WriteLine(string.Join(" | ", issues.Select(i => i.Message)));
            Assert.True(HasError(issues, "CARGA_NAO_FINITA"), lc.Name);
            Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, lc));
        }

        Assert.Empty(ModelValidator.ValidateLoadCase(model, new LoadCase("ok").Add(new NodalLoad(b, Fz: -10))));
    }

    /// <summary>
    /// Achado 12: face curva do tetraedro de 10 nós (nós de meio de aresta da face fora do plano dos vértices). A
    /// resultante da pressão uniforme numa superfície aberta só depende do contorno: ∫ n dA = ½·∮ x × dx (teorema de
    /// Stokes); aqui o contorno são as três arestas quadráticas, integradas à parte com Gauss de 2 pontos (exato). A
    /// carga de face por unidade de área soma t·A, com a área da superfície quadrática obtida por subdivisão fina e
    /// independente da regra de integração do elemento. Na face plana, nada nos cantos e um terço em cada meio de aresta.
    /// </summary>
    [Fact]
    public void Achado12_face_curva_do_tetraedro_quadratico()
    {
        const double lift = 0.15, pressure = 50;
        var m = Iso(30e6, 0.2);
        Node N(int id, double x, double y, double z) => new(id, x, y, z);
        // Face 0 = nós {0, 2, 1, 6, 5, 4} (no plano z = 0), com os meios de aresta erguidos para dentro (+z).
        var tet = new SolidElement(1, new[]
        {
            N(1, 0, 0, 0), N(2, 1, 0, 0), N(3, 0, 1, 0), N(4, 0, 0, 1),
            N(5, 0.5, 0, lift), N(6, 0.5, 0.5, lift), N(7, 0, 0.5, lift), N(8, 0, 0, 0.5), N(9, 0.5, 0, 0.5), N(10, 0, 0.5, 0.5),
        }, m);
        var matrices = new SolidMatrices(tet);
        var face = tet.Faces[0];
        Vector3 X(int i) => new(tet.Nodes[i].X, tet.Nodes[i].Y, tet.Nodes[i].Z);

        // Contorno: arestas quadráticas (vértice, meio, vértice) na ordem da face.
        var boundary = Vector3.Zero;
        var g = 1 / Math.Sqrt(3);
        for (var e = 0; e < 3; e++)
        {
            var p0 = X(face[e]);
            var p1 = X(face[(e + 1) % 3]);
            var mid = X(face[3 + e]);
            foreach (var t in new[] { (1 - g) / 2, (1 + g) / 2 })
            {
                var x = p0 * ((1 - t) * (1 - 2 * t)) + mid * (4 * t * (1 - t)) + p1 * (t * (2 * t - 1));
                var dx = p0 * (4 * t - 3) + mid * (4 - 8 * t) + p1 * (4 * t - 1);
                boundary += Vector3.Cross(x, dx) * 0.5;
            }
        }

        var expected = boundary * (-pressure) * 0.5;
        var forces = matrices.FacePressure(0, pressure);
        var total = new Vector3(Enumerable.Range(0, 10).Sum(i => forces[3 * i]), Enumerable.Range(0, 10).Sum(i => forces[3 * i + 1]), Enumerable.Range(0, 10).Sum(i => forces[3 * i + 2]));
        _out.WriteLine($"resultante da pressão: {total} (contorno {expected})");
        Near(expected.X, total.X, relative: 1e-12, absolute: 1e-10);
        Near(expected.Y, total.Y, relative: 1e-12, absolute: 1e-10);
        Near(expected.Z, total.Z, relative: 1e-12, absolute: 1e-10);

        // Área da superfície quadrática por subdivisão em 400² triângulos planos (independente da regra do elemento).
        Vector3 S(double r, double s)
        {
            double l1 = 1 - r - s, l2 = r, l3 = s;
            return X(face[0]) * (l1 * (2 * l1 - 1)) + X(face[1]) * (l2 * (2 * l2 - 1)) + X(face[2]) * (l3 * (2 * l3 - 1))
                + X(face[3]) * (4 * l1 * l2) + X(face[4]) * (4 * l2 * l3) + X(face[5]) * (4 * l3 * l1);
        }

        const int k = 400;
        var area = 0.0;
        for (var i = 0; i < k; i++)
        {
            for (var j = 0; i + j < k; j++)
            {
                double r0 = (double)i / k, s0 = (double)j / k, h = 1.0 / k;
                area += Vector3.Cross(S(r0 + h, s0) - S(r0, s0), S(r0, s0 + h) - S(r0, s0)).Length / 2;
                if (i + j < k - 1)
                {
                    area += Vector3.Cross(S(r0 + h, s0 + h) - S(r0 + h, s0), S(r0, s0 + h) - S(r0 + h, s0)).Length / 2;
                }
            }
        }

        var traction = matrices.FaceLoad(0, new[] { 0.0, 0, 10 });
        var tz = Enumerable.Range(0, 10).Sum(i => traction[3 * i + 2]);
        _out.WriteLine($"área curva {area:F6} (plana 0,5); carga de face {tz / 10:F6}");
        Assert.True(area > 0.5 * 1.02, "a face deveria ser curva");
        Near(10 * area, tz, relative: 2e-4);

        var flat = new SolidMatrices(new SolidElement(2, new[]
        {
            N(1, 0, 0, 0), N(2, 1, 0, 0), N(3, 0, 1, 0), N(4, 0, 0, 1),
            N(5, 0.5, 0, 0), N(6, 0.5, 0.5, 0), N(7, 0, 0.5, 0), N(8, 0, 0, 0.5), N(9, 0.5, 0, 0.5), N(10, 0, 0.5, 0.5),
        }, m)).FacePressure(0, pressure);
        foreach (var corner in new[] { 0, 1, 2 })
        {
            Near(0, flat[3 * corner + 2], absolute: 1e-12);
        }

        foreach (var middle in new[] { 4, 5, 6 })
        {
            Near(pressure * 0.5 / 3, flat[3 * middle + 2], relative: 1e-12);
        }
    }

    /// <summary>
    /// Achados 13 e 14: recuperação nodal não atravessa interfaces. Placa de dois painéis lado a lado (espessuras
    /// 0,1 e 0,2 m, interface ao longo de x) esticada em x com alongamento imposto: εx igual nos dois e Nx = E·t·εx
    /// (com ν = 0) em cada lado; no nó da interface cada lado devolve o seu Nx e a mesma tensão σx = E·εx, e sem a
    /// escolha do lado a chamada recusa. O mesmo com dois blocos sólidos de E diferentes lado a lado.
    /// </summary>
    [Fact]
    public void Achados13e14_recuperacao_nodal_por_grupo()
    {
        const double e = 30e6, strain = 1e-4, length = 2, width = 1;
        var model = new StructuralModel();
        var thin = PanelMesher.Quadrilateral(model, new Vector3(0, 0, 0), new Vector3(length, 0, 0), new Vector3(length, width, 0), new Vector3(0, width, 0),
            4, 2, new PanelProperties(0.1, Iso(e, 0)));
        var thick = PanelMesher.Quadrilateral(model, new Vector3(0, width, 0), new Vector3(length, width, 0), new Vector3(length, 2 * width, 0), new Vector3(0, 2 * width, 0),
            4, 2, new PanelProperties(0.2, Iso(e, 0)));
        var lc = new LoadCase("ε");
        foreach (var n in model.Nodes)
        {
            var root = n.X < 1e-9;
            var end = Math.Abs(n.X - length) < 1e-9;
            model.AddSupport(new Support(n, new[] { root || end, root && n.Y < 1e-9, true, true, true, false }));
            if (end)
            {
                lc.Add(new SupportDisplacement(n, Ux: strain * length));
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var interfaceNode = model.Nodes.First(n => Math.Abs(n.Y - width) < 1e-9 && Math.Abs(n.X - length / 2) < 1e-9);
        Assert.Throws<ArgumentException>(() => r.ShellAtNode(interfaceNode.Id));
        Assert.Throws<ArgumentException>(() => r.ShellStressAtNode(interfaceNode.Id));
        Assert.Throws<ArgumentException>(() => r.ShellAverageAtNode(interfaceNode.Id));
        foreach (var (side, t) in new[] { (thin.Shells, 0.1), (thick.Shells, 0.2) })
        {
            Near(e * t * strain, r.ShellAtNode(interfaceNode.Id, side).Nx, relative: 1e-6);
            Near(e * t * strain, r.ShellAverageAtNode(interfaceNode.Id, side).Nx, relative: 1e-6);
            Near(e * strain, r.ShellStressAtNode(interfaceNode.Id, side).Middle.Sx, relative: 1e-6);
        }

        var solids = new StructuralModel();
        var soft = SolidMesher.Box(solids, new Vector3(0, 0, 0), new Vector3(length, width, width), 2, 1, 1, Iso(e, 0), SolidMeshType.Hexahedra);
        var stiff = SolidMesher.Box(solids, new Vector3(0, width, 0), new Vector3(length, 2 * width, width), 2, 1, 1, Iso(3 * e, 0), SolidMeshType.Hexahedra);
        var lcs = new LoadCase("ε");
        foreach (var n in solids.Nodes)
        {
            if (n.X < 1e-9)
            {
                solids.AddSupport(new Support(n, new[] { true, n.Y < 1e-9, n.Z < 1e-9, false, false, false }));
            }
            else if (Math.Abs(n.X - length) < 1e-9)
            {
                solids.AddSupport(new Support(n, new[] { true, false, false, false, false, false }));
                lcs.Add(new SupportDisplacement(n, Ux: strain * length));
            }
        }

        var rs = LinearStaticAnalysis.Run(solids, lcs);
        var shared = solids.Nodes.First(n => Math.Abs(n.Y - width) < 1e-9 && Math.Abs(n.X - length / 2) < 1e-9 && n.Z < 1e-9);
        Assert.Throws<ArgumentException>(() => rs.SolidStressAtNode(shared.Id));
        Near(e * strain, rs.SolidStressAtNode(shared.Id, soft.Solids).Sx, relative: 1e-6);
        Near(3 * e * strain, rs.SolidStressAtNode(shared.Id, stiff.Solids).Sx, relative: 1e-6);
    }

    /// <summary>
    /// Achado 15: momento súbito e constante na ponta de um balanço com massa só na translação (o giro não tem
    /// inércia). Condensando o giro, a ponta é um oscilador com k = 3·EI/L³ e força equivalente 3·M/(2·L): u(t) =
    /// u_st·(1 − cos ωt), u_st = M·L²/(2·EI) (Chopra, Dynamics of Structures, cap. 4; condensação estática, cap. 9).
    /// O giro começa já no equilíbrio estático do grau sem massa, sem transiente espúrio.
    /// </summary>
    [Fact]
    public void Achado15_condicao_inicial_nos_graus_sem_massa()
    {
        const double l = 3, mass = 2.5, moment = 10;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerX(b));
        var k = 3 * EI / (l * l * l);
        var w = Math.Sqrt(k / mass);
        var period = 2 * Math.PI / w;
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, mass) } };
        var options = new TimeHistoryOptions
        {
            TimeStep = period / 400,
            Duration = 2 * period,
            Load = new LoadCase("M").Add(new NodalLoad(b, My: moment)),
            LoadFunction = new TimeFunction(new[] { 0.0, 10 * period }, new[] { 1.0, 1.0 }),
        };
        var direct = TimeHistoryAnalysis.RunDirect(model, options, masses);
        var u = direct.History(x => x.Displacement(2).Uz);
        var staticResult = LinearStaticAnalysis.Run(model, options.Load);
        var uStatic = staticResult.Displacement(2).Uz;
        Near(moment * l * l / (2 * EI), Math.Abs(uStatic), relative: 1e-9);
        var worst = 0.0;
        for (var i = 0; i < u.Length; i++)
        {
            worst = Math.Max(worst, Math.Abs(u[i] - uStatic * (1 - Math.Cos(w * direct.Times[i]))) / Math.Abs(uStatic));
        }

        _out.WriteLine($"maior diferença para u_st·(1 − cos ωt): {worst:P3} de u_st");
        Assert.True(worst < 1e-3, $"diferença {worst}");
        // No instante 0 o giro é o do equilíbrio do grau sem massa com a translação parada: θ = M·L/(4·EI).
        var rotation = direct.History(x => x.Displacement(2).Ry);
        Near(moment * l / (4 * EI), Math.Abs(rotation[0]), relative: 1e-9);
    }

    /// <summary>
    /// Achado 16: rigidez dinâmica regular com pivô nulo na diagonal. Dois trechos de treliça em série (k cada) com
    /// massas 2m e m; em Ω² = k/m as duas diagonais de K − Ω²·M zeram e a matriz fica [0 −k; −k 0], regular. A
    /// fatoração sem pivotamento falha, a confirmação com pivotamento resolve: força F na ponta dá u_meio = −F/k e
    /// u_ponta = 0 (antirressonância), sem acusar ressonância.
    /// </summary>
    [Fact]
    public void Achado16_pivo_nulo_nao_e_ressonancia()
    {
        const double l = 2, mass = 3, force = 5;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var c = model.AddPlaneNode(3, 2 * l, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel, MemberBehavior.Truss));
        model.AddMember(new Member(2, b, c, PlaneSection, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { false, false, true, false, false, false }));
        model.AddSupport(new Support(c, new[] { false, false, true, false, false, false }));
        var k = E * A / l;
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, 2 * mass), new NodalMass(c, mass) } };
        var r = HarmonicAnalysis.Run(model, new LoadCase("F").Add(new NodalLoad(c, Fx: force)), Math.Sqrt(k / mass), masses);
        Near(force / k, r.Amplitude(x => x.Displacement(2).Ux), relative: 1e-9);
        Near(0, r.Amplitude(x => x.Displacement(3).Ux), absolute: 1e-9 * force / k);
    }

    // ---- Relatório de auditoria de 02/12/2026 (40 itens): itens que não estavam na edição parcial ----

    /// <summary>
    /// Item 16: casca com ortotropia completa não precisa de E e G isótropos (a rigidez vem só de E1, E2, ν12, G12,
    /// G13 e G23). Item 39: barra de seção variável com Iz da ponta final nula é recusada no pórtico espacial (antes o
    /// motor trocava por 1,0 sem avisar).
    /// </summary>
    [Fact]
    public void Itens16e39_validacao_pelos_parametros_usados()
    {
        var model = new StructuralModel();
        var n = new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) }.Select((q, i) => model.AddNode(i + 1, q.Item1, q.Item2, 0)).ToArray();
        model.AddShell(new ShellElement(1, n[0], n[1], n[2], n[3], 0.1, new Material("só ortotropia", 0))
        {
            Orthotropy = new OrthotropicMaterial(30e6, 10e6, 0.2, 5e6, 4e6, 4e6),
        });
        model.AddSupport(Support.Fixed(n[0]));
        Assert.False(HasError(model.Validate(), "CASCA_INVALIDA"));

        var frame = new StructuralModel();
        var a = frame.AddNode(1, 0, 0, 0);
        var b = frame.AddNode(2, 3, 0, 0);
        frame.AddMember(new Member(1, a, b, SpaceSection, Steel3D) { SectionAtEnd = new Section("ponta", A, Iy, 0, J) });
        frame.AddSupport(Support.Fixed(a));
        Assert.True(HasError(frame.Validate(), "PROPRIEDADE_INVALIDA"));
    }

    /// <summary>Itens 19, 22, 24, 27 e 35: domínios das leis constitutivas e de ligação conferidos na criação.</summary>
    [Fact]
    public void Itens19a35_dominios_das_leis()
    {
        Assert.Throws<ArgumentException>(() => UniaxialMaterial.ElasticPlastic(200e6, 250e3, 1));
        Assert.Throws<ArgumentException>(() => UniaxialMaterial.ElasticPlastic(200e6, 250e3, -0.1));
        Assert.Throws<ArgumentException>(() => UniaxialMaterial.ElasticPlastic(200e6, double.NaN));
        Assert.NotNull(UniaxialMaterial.ElasticPlastic(200e6, 250e3, 0.5));

        Assert.Throws<ArgumentException>(() => LinkLaw.MultiLinear(Array.Empty<(double, double)>()));
        Assert.Throws<ArgumentException>(() => LinkLaw.MultiLinear(new[] { (0.0, 0.0), (0.02, 10.0), (0.01, 12.0) }));
        Assert.Throws<ArgumentException>(() => LinkLaw.MultiLinear(new[] { (0.0, 0.0), (0.01, double.NaN) }));
        Assert.Throws<ArgumentException>(() => LinkLaw.Plastic(1000, 10, 1.2));
        Assert.Throws<ArgumentException>(() => LinkLaw.Gap(-5));
        Assert.Throws<ArgumentException>(() => LinkLaw.Damper(double.PositiveInfinity));

        Assert.Throws<ArgumentException>(() => new SolidPlasticMaterial(double.NaN).Check());
        Assert.Throws<ArgumentException>(() => (new SolidPlasticMaterial(250e3) { HardeningModulus = double.PositiveInfinity }).Check());

        var creep = new TimeProperties((t, t0) => -0.5);
        Assert.Throws<ArgumentException>(() => creep.Creep(100, 28));
        Assert.Throws<ArgumentException>(() => TimeProperties.CheckAging(1.5));
        Assert.Throws<ArgumentException>(() => LayerMaterial.VonMises(200e6, 0.3, 0));
    }

    /// <summary>
    /// Item 23: mola entre um apoio com recalque δ e um nó livre preso por uma barra de treliça (rigidez k_b) a um
    /// apoio fixo. A mola vê o recalque: u = k·δ/(k + k_b) no nó livre e força k·(u − δ) na mola (antes o recalque do
    /// grau restringido ficava fora da deformação da ligação e a mola não trabalhava).
    /// </summary>
    [Fact]
    public void Item23_ligacao_ve_recalque_do_apoio()
    {
        const double l = 2, k = 5000, settlement = 0.01;
        var model = StructuralModel.Plane();
        var support = model.AddPlaneNode(1, 0, 0);
        var free = model.AddPlaneNode(2, l, 0);
        var anchor = model.AddPlaneNode(3, 2 * l, 0);
        model.AddMember(new Member(1, free, anchor, PlaneSection, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Fixed(support));
        model.AddSupport(new Support(free, new[] { false, true, true, true, true, true }));
        model.AddSupport(Support.Pinned(anchor));
        var kb = E * A / l;
        var links = new[] { new NonlinearLink(support, free, new Vector3(1, 0, 0), LinkLaw.Plastic(k, 1e9)) };
        var step = NonlinearLinkAnalysis.RunStatic(model, new LoadCase("δ").Add(new SupportDisplacement(support, Ux: settlement)), links, steps: 2)[^1];
        var u = step.State.Displacement(2).Ux;
        Near(k * settlement / (k + kb), u, relative: 1e-9);
        Near(k * (u - settlement), step.Links[0].Force, relative: 1e-9);
    }

    /// <summary>
    /// Item 25: integral das partes positiva e negativa de uma superfície de influência que troca de sinal dentro do
    /// elemento. Triângulo com valores (1, −1, −1): parte positiva = A/12 e negativa = −5A/12 (recorte exato do campo
    /// linear). Quadrado unitário com v = x − 0,5: ±1/8. Antes a média das partes truncadas nos nós dava A/3 e 1/4.
    /// </summary>
    [Fact]
    public void Item25_superficie_de_influencia_com_troca_de_sinal()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 2, 0, 0);
        var n3 = model.AddNode(3, 0, 1, 0);
        var n4 = model.AddNode(4, 1, 0, 0);
        var n5 = model.AddNode(5, 1, 1, 0);
        var tri = new ShellElement(1, n1, n2, n3, 0.1, Iso(30e6, 0.2));
        var (p, ng) = InfluenceSurface.SignedIntegrals(tri, new[] { 1.0, -1, -1 });
        Near(tri.Area / 12, p, relative: 1e-12);
        Near(-5 * tri.Area / 12, ng, relative: 1e-12);
        var quad = new ShellElement(2, n1, n4, n5, n3, 0.1, Iso(30e6, 0.2));
        var (pq, nq) = InfluenceSurface.SignedIntegrals(quad, new[] { -0.5, 0.5, 0.5, -0.5 });
        Near(0.125, pq, relative: 1e-12);
        Near(-0.125, nq, relative: 1e-12);
    }

    /// <summary>
    /// Item 31: caso de carga sem função do tempo vale como carga constante aplicada em t = 0 nas duas análises no
    /// tempo (antes o histórico linear a ignorava). Oscilador sob degrau: u = (F/k)·(1 − cos ωt) (Chopra, cap. 4).
    /// </summary>
    [Fact]
    public void Item31_carga_sem_funcao_do_tempo_e_constante()
    {
        const double l = 3, mass = 2.5, force = 10;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerX(b));
        var k = 3 * EI / (l * l * l);
        var w = Math.Sqrt(k / mass);
        var period = 2 * Math.PI / w;
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, mass) } };
        var options = new TimeHistoryOptions { TimeStep = period / 40, Duration = 2 * period, Load = new LoadCase("F").Add(new NodalLoad(b, Fz: force)) };
        var modal = TimeHistoryAnalysis.RunModal(ModalAnalysis.Run(model, 1, masses), options);
        var u = modal.History(x => x.Displacement(2).Uz);
        for (var i = 0; i < u.Length; i += 5)
        {
            Near(force / k * (1 - Math.Cos(w * modal.Times[i])), u[i], relative: 1e-9, absolute: 1e-12);
        }

        var links = NonlinearLinkAnalysis.RunTimeHistory(model, options, Array.Empty<NonlinearLink>(), masses);
        var direct = TimeHistoryAnalysis.RunDirect(model, options, masses);
        Near(direct.History(x => x.Displacement(2).Uz)[^1], links.Displacement(b, 2)[^1], relative: 1e-6);
    }

    /// <summary>
    /// Item 38: a tolerância dos momentos usa só escalas de momento. Forças de 10⁶ kN sem momento e resíduo de momento
    /// de 10⁻³ kN·m com escala de momentos 10: antes passava (escala tomada das forças), agora acusa.
    /// </summary>
    [Fact]
    public void Item38_escala_de_momentos_separada()
    {
        var check = new EquilibriumCheck(new Resultant(1e6, 0, 0, 0, 0, 1e-3), new Resultant(-1e6, 0, 0, 0, 0, 0), 2e6, 10);
        Assert.False(check.IsSatisfied());
        var fine = new EquilibriumCheck(new Resultant(1e6, 0, 0, 0, 0, 1e-8), new Resultant(-1e6, 0, 0, 0, 0, 0), 2e6, 10);
        Assert.True(fine.IsSatisfied());
    }

    /// <summary>Item 26: pushover parado pelo limite de eventos diz que a curva é parcial (exemplo 1-026 do SAP2000).</summary>
    [Fact]
    public void Item26_pushover_parcial_avisa()
    {
        var mat = new Material("1-026", 3600, 0, 1500);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 24, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("12x18", 216, 5832, 180), mat));
        model.AddSupport(Support.Fixed(a));
        var hinges = new[] { new PlasticHinge(beam, MemberEnd.Start, HingeComponent.MomentY, new[] { (0.0, 1440.0), (0.04, 1920.0), (0.04, 480.0) }) };
        var steps = PushoverAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fz: 1)), hinges,
            new PushoverOptions { ControlNode = b, ControlComponent = 2, TargetDisplacement = 2, MaxEvents = 1 });
        Assert.Contains("Limite de 1 eventos", steps[^1].Event);
    }

    /// <summary>
    /// Item 37: controle por deslocamento num grau que a carga não desloca (Ux da ponta de um balanço sob carga
    /// transversal, em pequenos deslocamentos) dá erro de entrada claro, não um fator de carga sem sentido.
    /// </summary>
    [Fact]
    public void Item37_grau_de_controle_sem_resposta()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 2, 0);
        var m = model.AddMember(new Member(1, a, b, Section.Plane("viga", 0.08, 0.2 * 0.064 / 12), new Material("aço", 200e6, 0, 80e6)));
        model.AddSupport(Support.Fixed(a));
        var fibers = FiberSection.Rectangle(0.2, 0.4, UniaxialMaterial.ElasticPlastic(200e6, 250e3), 20);
        var error = Assert.Throws<ArgumentException>(() => FiberFrameAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fz: -1)),
            new Dictionary<Member, FiberSection> { [m] = fibers },
            new FiberFrameOptions { Steps = 2, ControlNode = b, ControlComponent = 0, TargetDisplacement = 1e-3 }));
        Assert.Contains("controle", error.Message);
    }
}
