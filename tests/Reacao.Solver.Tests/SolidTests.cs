using Reacao.Core.IO;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Elementos sólidos: teste da malha, viga reta de MacNeal e Harder ("A proposed standard set of problems to test
/// finite element accuracy", Finite Elements in Analysis and Design, 1985), soluções fechadas de barra e vibração axial.
/// </summary>
public class SolidTests
{
    private readonly ITestOutputHelper _out;

    public SolidTests(ITestOutputHelper output) => _out = output;

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    private static Material Iso(double e, double nu, double weight = 0, double density = 0) =>
        new("isotrópico", e, weight, e / (2 * (1 + nu)), 0, density);

    private static Support Fix(Node n, bool ux = false, bool uy = false, bool uz = false) =>
        new(n, new[] { ux, uy, uz, false, false, false });

    /// <summary>
    /// Teste da malha: cubo de 2 × 2 × 2 em oito elementos com o nó central fora do lugar; deslocamento linear
    /// imposto no contorno. O nó interno segue o mesmo campo e as tensões são constantes (σ = D·ε).
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    public void Teste_da_malha_de_solidos(SolidMeshType type)
    {
        const double e = 1e6, nu = 0.25;
        var model = new StructuralModel();
        var mat = Iso(e, nu);
        // Malha com o nó central deslocado: oito blocos de cantos gerais.
        var centre = V(1.15, 0.9, 1.1);
        Vector3 P(int i, int j, int k) => i == 1 && j == 1 && k == 1 ? centre : V(i, j, k);
        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                for (var k = 0; k < 2; k++)
                {
                    SolidMesher.Block(
                        model,
                        new[]
                        {
                            P(i, j, k), P(i + 1, j, k), P(i + 1, j + 1, k), P(i, j + 1, k),
                            P(i, j, k + 1), P(i + 1, j, k + 1), P(i + 1, j + 1, k + 1), P(i, j + 1, k + 1),
                        },
                        1, 1, 1, mat, type);
                }
            }
        }

        static (double, double, double) Field(Node n) =>
            (1e-3 * (2 * n.X + n.Y + n.Z) / 2, 1e-3 * (n.X + 2 * n.Y + n.Z) / 2, 1e-3 * (n.X + n.Y + 2 * n.Z) / 2);
        var lc = new LoadCase("contorno");
        foreach (var n in model.Nodes)
        {
            var boundary = new[] { n.X, n.Y, n.Z }.Any(c => Math.Abs(c) < 1e-9 || Math.Abs(c - 2) < 1e-9);
            if (boundary)
            {
                var (ux, uy, uz) = Field(n);
                model.AddSupport(Fix(n, true, true, true));
                lc.Add(new SupportDisplacement(n, ux, uy, uz));
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        foreach (var n in model.Nodes)
        {
            var (ux, uy, uz) = Field(n);
            var d = r.Displacement(n.Id);
            Near(ux, d.Ux, relative: 1e-9, absolute: 1e-12);
            Near(uy, d.Uy, relative: 1e-9, absolute: 1e-12);
            Near(uz, d.Uz, relative: 1e-9, absolute: 1e-12);
        }

        // ε = 10⁻³ nas normais e γ = 10⁻³ nas distorções.
        var lambda = e * nu / ((1 + nu) * (1 - 2 * nu));
        var g = e / (2 * (1 + nu));
        foreach (var s in model.Solids)
        {
            var stress = r.Solid(s.Id);
            Near(1e-3 * (3 * lambda + 2 * g), stress.Sx, relative: 1e-8);
            Near(1e-3 * (3 * lambda + 2 * g), stress.Sz, relative: 1e-8);
            Near(1e-3 * g, stress.Sxy, relative: 1e-8);
            Near(1e-3 * g, stress.Szx, relative: 1e-8);
        }
    }

    /// <summary>
    /// Viga reta de MacNeal e Harder (6 × 0,2 × 0,1, E = 10⁷, ν = 0,3, carga unitária na ponta): alongamento 3,0·10⁻⁵,
    /// flecha no plano 0,1081 e fora do plano 0,4321. Malha regular de seis hexaedros, como no artigo; o hexaedro
    /// com modos incompatíveis fica dentro de 3%. Tetraedros de 10 nós numa malha de 12 × 1 × 1 células.
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra, 6, 0.03)]
    [InlineData(SolidMeshType.QuadraticTetrahedra, 12, 0.05)]
    public void Viga_reta_de_MacNeal_e_Harder_em_solidos(SolidMeshType type, int divisions, double tolerance)
    {
        var model = new StructuralModel();
        var mesh = SolidMesher.Box(model, V(0, 0, 0), V(6, 0.1, 0.2), divisions, 1, 1, Iso(1e7, 0.3), type);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        var tip = model.Nodes.Where(n => Math.Abs(n.X - 6) < 1e-9).ToList();
        // Carga unitária distribuída como tração uniforme na face da ponta (consistente com o elemento).
        var faces = model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - 6) < 1e-9))
            .ToList();
        double Tip(Vector3 direction, Func<NodeDisplacement, double> component)
        {
            var lc = new LoadCase("ponta");
            foreach (var (solid, face, _) in faces)
            {
                lc.Add(new SolidFaceLoad(solid, face, direction * (1 / (0.1 * 0.2))));
            }

            var r = LinearStaticAnalysis.Run(model, lc);
            Assert.True(r.Equilibrium.IsSatisfied(1e-7));
            return mesh.Plane(0, divisions).Average(n => component(r.Displacement(n.Id)));
        }

        var axial = Tip(V(1, 0, 0), d => d.Ux);
        var inPlane = Tip(V(0, 0, 1), d => d.Uz);
        var outOfPlane = Tip(V(0, 1, 0), d => d.Uy);
        _out.WriteLine($"{type}: alongamento {axial:E4} (3,0E-5); no plano {inPlane:F4} (0,1081); fora do plano {outOfPlane:F4} (0,4321)");
        Near(3.0e-5, axial, relative: 0.015);
        Near(0.1081, inPlane, relative: tolerance);
        Near(0.4321, outOfPlane, relative: tolerance);
    }

    /// <summary>
    /// Pilar de sólidos com peso próprio e pressão no topo (ν = 0,3, laterais livres, base com apoios que deixam a
    /// seção dilatar): tensão vertical p + γ·(H − z), encurtamento p·H/E + γ·H²/(2·E), reação igual ao peso mais a
    /// carga, e 1ª frequência axial ω = (π/2H)·√(E/ρ) (barra fixa-livre; Chopra, Dynamics of Structures, cap. 17).
    /// </summary>
    [Fact]
    public void Pilar_de_solidos_com_peso_proprio_pressao_e_vibracao_axial()
    {
        const double e = 30e6, nu = 0.3, height = 4, side = 0.5, gamma = 25, p = 800, rho = 2.5;
        var model = new StructuralModel();
        var mesh = SolidMesher.Box(model, V(0, 0, 0), V(side, side, height), 2, 2, 16, Iso(e, nu, gamma, rho));
        foreach (var n in mesh.Plane(2, 0))
        {
            model.AddSupport(Fix(n, n.X == 0, n.Y == 0, true));
        }

        var lc = new LoadCase("pp + p", includeSelfWeight: true);
        foreach (var s in model.Solids.Where(s => s.Nodes.Any(n => Math.Abs(n.Z - height) < 1e-9)))
        {
            lc.Add(new SolidFaceLoad(s, 1, V(0, 0, -p)));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(gamma * side * side * height + p * side * side, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
        Near(-(p * height / e + gamma * height * height / (2 * e)), mesh.Plane(2, 16).Average(n => r.Displacement(n.Id).Uz), relative: 1e-4);
        var bottom = model.Solids.First();
        var z = bottom.Nodes.Average(n => n.Z);
        Near(-(p + gamma * (height - z)), r.Solid(bottom.Id).Sz, relative: 1e-6);
        Near(0, r.Solid(bottom.Id).Sx, absolute: 1e-3 * p);
        Near(p + gamma * (height - z), r.Solid(bottom.Id).VonMises, relative: 1e-3);
        Near(-(p + gamma * (height - z)), r.Solid(bottom.Id).Principal.S3, relative: 1e-6);

        // Vibração axial: laterais guiadas para o modo ser de barra (ν não entra).
        foreach (var n in model.Nodes.Where(n => model.GetSupport(n.Id) is null))
        {
            model.AddSupport(Fix(n, true, true));
        }

        var guided = new StructuralModel();
        var guidedMesh = SolidMesher.Box(guided, V(0, 0, 0), V(side, side, height), 1, 1, 40, Iso(e, 0, gamma, rho));
        foreach (var n in guided.Nodes)
        {
            guided.AddSupport(Fix(n, true, true, n.Z == 0));
        }

        var modal = ModalAnalysis.Run(guided, 1);
        Near(rho * side * side * height, modal.TotalMass, relative: 1e-12);
        Near(Math.PI / (2 * height) * Math.Sqrt(e / rho), modal.Modes[0].AngularFrequency, relative: 2e-3);
        Assert.Equal(41 * 4, guidedMesh.Grid.Length);

        // Arquivo de modelo: sólidos e cargas de face gravados e relidos.
        model.AddLoadCase(lc);
        var copy = ModelFile.FromJson(ModelFile.ToJson(model));
        Assert.Equal(model.Solids.Count, copy.Solids.Count);
        Assert.Equal(lc.SolidFaceLoads.Count, copy.LoadCases[0].SolidFaceLoads.Count);
    }

    /// <summary>
    /// Sólido ligado a barra e a casca no mesmo modelo: bloco de sólidos com um pilar (barra) saindo do topo, ligado
    /// aos nós do topo do bloco por corpo rígido. A força horizontal no topo do pilar chega à base do bloco: reações
    /// fecham com a estática.
    /// </summary>
    [Fact]
    public void Bloco_de_solidos_com_pilar_ligado_por_corpo_rigido()
    {
        var model = new StructuralModel();
        var concrete = Iso(30e6, 0.2, 25);
        var mesh = SolidMesher.Box(model, V(-1, -1, 0), V(2, 2, 1), 4, 4, 2, concrete);
        foreach (var n in mesh.Plane(2, 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        var foot = mesh.Grid[2, 2, 2];
        var top = model.AddNode(9000, 0, 0, 4);
        model.AddMember(new Member(1, foot, top, SpaceSection, Steel3D));
        // A barra precisa transmitir momento ao bloco: os nós vizinhos do topo acompanham o pé do pilar.
        model.AddRigidBody("pé do pilar", foot, mesh.Grid[1, 2, 2], mesh.Grid[3, 2, 2], mesh.Grid[2, 1, 2], mesh.Grid[2, 3, 2]);
        var lc = new LoadCase("H", includeSelfWeight: true).Add(new NodalLoad(top, Fx: 40, Fz: -200));
        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(-40, r.Reactions.Sum(x => x.Fx), relative: 1e-9);
        Near(200 + 25 * 4, r.Reactions.Sum(x => x.Fz), relative: 1e-6);
        // Momento de tombamento na base: 40 × 4, equilibrado pelas reações verticais.
        Near(40 * 4, r.Reactions.Sum(x => x.Fz * model.GetNode(x.NodeId).X), relative: 1e-6);
        Assert.True(r.Displacement(top.Id).Ux > 0);
    }

    /// <summary>
    /// Solver iterativo (gradientes conjugados precondicionados): o mesmo resultado da fatoração direta num bloco de
    /// sólidos de 14 × 14 × 14 (10 mil incógnitas) e num pavimento de cascas com vigas e pilares.
    /// </summary>
    [Fact]
    public void Solver_iterativo_da_o_mesmo_resultado_do_direto()
    {
        var model = new StructuralModel();
        var mesh = SolidMesher.Box(model, V(0, 0, 0), V(2, 2, 3), 14, 14, 14, Iso(30e6, 0.2, 25));
        foreach (var n in mesh.Plane(2, 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        var lc = new LoadCase("pp + H", includeSelfWeight: true).Add(new NodalLoad(mesh.Grid[14, 14, 14], Fx: 500, Fy: -300));
        var direct = LinearStaticAnalysis.Run(model, lc);
        var iterative = LinearStaticAnalysis.Run(model, lc, EquationSolver.Iterative);
        _out.WriteLine(iterative.Notes.Last());
        var top = mesh.Grid[14, 14, 14].Id;
        Near(direct.Displacement(top).Ux, iterative.Displacement(top).Ux, relative: 1e-7);
        Near(direct.Displacement(top).Uz, iterative.Displacement(top).Uz, relative: 1e-7);
        Near(direct.Solid(1).Sz, iterative.Solid(1).Sz, relative: 1e-6);
        Assert.True(iterative.Equilibrium.IsSatisfied(1e-7));

        var floor = new StructuralModel();
        var concrete = Iso(27e6, 0.2, 25);
        var slab = PanelMesher.Quadrilateral(floor, V(0, 0, 3), V(6, 0, 3), V(6, 4, 3), V(0, 4, 3), 12, 8, new PanelProperties(0.12, concrete));
        var corners = new[] { slab.Grid[0, 0]!, slab.Grid[12, 0]!, slab.Grid[12, 8]!, slab.Grid[0, 8]! };
        for (var i = 0; i < 4; i++)
        {
            var foot = floor.AddNode(5000 + i, corners[i].X, corners[i].Y, 0);
            floor.AddSupport(Support.Fixed(foot));
            floor.AddMember(new Member(i + 1, foot, corners[i], SpaceSection, Steel3D));
        }

        var q = new LoadCase("q", includeSelfWeight: true);
        var a = LinearStaticAnalysis.Run(floor, q);
        var b = LinearStaticAnalysis.Run(floor, q, EquationSolver.Iterative);
        Near(a.Displacement(slab.Grid[6, 4]!.Id).Uz, b.Displacement(slab.Grid[6, 4]!.Id).Uz, relative: 1e-6);
        Near(a.Reaction(5000).Fz, b.Reaction(5000).Fz, relative: 1e-7);
    }

    /// <summary>
    /// Variação uniforme de temperatura em sólidos: bloco livre dilata α·ΔT em todas as direções sem tensão; com a
    /// dilatação impedida nas três direções, σ = −E·α·ΔT/(1 − 2ν) (Timoshenko e Goodier, Theory of Elasticity,
    /// 3ª ed., cap. 13, tensões térmicas com deformação impedida).
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra)]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    public void Solidos_com_variacao_de_temperatura(SolidMeshType type)
    {
        const double e = 30e6, nu = 0.2, alpha = 1e-5, dt = 40;
        var material = new Material("concreto", e, 0, e / (2 * (1 + nu)), alpha);
        StructuralModel Build(bool confined, out LoadCase lc)
        {
            var model = new StructuralModel();
            SolidMesher.Box(model, V(0, 0, 0), V(2, 1, 1.5), 3, 2, 2, material, type);
            foreach (var n in model.Nodes)
            {
                var x = n.X == 0 || (confined && Math.Abs(n.X - 2) < 1e-9);
                var y = n.Y == 0 || (confined && Math.Abs(n.Y - 1) < 1e-9);
                var z = n.Z == 0 || (confined && Math.Abs(n.Z - 1.5) < 1e-9);
                if (x || y || z)
                {
                    model.AddSupport(Fix(n, x, y, z));
                }
            }

            lc = new LoadCase("ΔT");
            foreach (var solid in model.Solids)
            {
                lc.Add(new SolidTemperature(solid, dt));
            }

            return model;
        }

        var free = Build(false, out var lcFree);
        var r = LinearStaticAnalysis.Run(free, lcFree);
        var corner = free.Nodes.Single(n => Math.Abs(n.X - 2) < 1e-9 && Math.Abs(n.Y - 1) < 1e-9 && Math.Abs(n.Z - 1.5) < 1e-9);
        Near(alpha * dt * 2, r.Displacement(corner.Id).Ux, relative: 1e-9);
        Near(alpha * dt * 1.5, r.Displacement(corner.Id).Uz, relative: 1e-9);
        foreach (var solid in free.Solids)
        {
            Near(0, r.Solid(solid.Id).VonMises, absolute: 1e-6);
            Near(0, r.Solid(solid.Id).Sx, absolute: 1e-6);
        }

        var held = Build(true, out var lcHeld);
        var rh = LinearStaticAnalysis.Run(held, lcHeld);
        var expected = -e * alpha * dt / (1 - 2 * nu);
        foreach (var solid in held.Solids)
        {
            Near(expected, rh.Solid(solid.Id).Sx, relative: 1e-9);
            Near(expected, rh.Solid(solid.Id).Sz, relative: 1e-9);
            Near(expected, rh.SolidAtNode(solid.Id, 0).Sy, relative: 1e-9);
        }
    }

    /// <summary>
    /// Tensões nos nós dos sólidos: viga em balanço com força na ponta, ν = 0. Na fibra de cima da seção do meio,
    /// σx = P·(L − x)·(h/2)/I (flexão simples; Timoshenko e Goodier, Theory of Elasticity, 3ª ed., art. 21, viga em
    /// balanço com carga na ponta). No centro do elemento a tensão de flexão é nula; no nó ela aparece.
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra, 8, 0.02)]
    [InlineData(SolidMeshType.QuadraticTetrahedra, 12, 0.06)]
    public void Tensoes_nos_nos_dos_solidos_na_flexao(SolidMeshType type, int divisions, double tolerance)
    {
        const double length = 4, width = 0.2, height = 0.4, p = 10;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(length, width, height), divisions, 1, 2, Iso(2e7, 0), type);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        var lc = new LoadCase("ponta");
        foreach (var (solid, face) in model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - length) < 1e-9))
            .Select(x => (x.Solid, x.Face)))
        {
            lc.Add(new SolidFaceLoad(solid, face, V(0, 0, -p / (width * height))));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var x = length / 2;
        var top = model.Nodes.First(n => Math.Abs(n.X - x) < 1e-9 && n.Y == 0 && Math.Abs(n.Z - height) < 1e-9);
        var bottom = model.Nodes.First(n => Math.Abs(n.X - x) < 1e-9 && n.Y == 0 && n.Z == 0);
        var inertia = width * Math.Pow(height, 3) / 12;
        var sigma = p * (length - x) * (height / 2) / inertia;
        _out.WriteLine($"{type}: σx em cima {r.SolidStressAtNode(top.Id).Sx:F1} (esperado {sigma:F1})");
        Near(sigma, r.SolidStressAtNode(top.Id).Sx, relative: tolerance);
        Near(-sigma, r.SolidStressAtNode(bottom.Id).Sx, relative: tolerance);
    }

    /// <summary>
    /// O solver iterativo acusa mecanismo: bloco apoiado só na vertical (livre para deslizar e girar no plano) com
    /// força horizontal. O solver direto acusa pelo pivô nulo; o iterativo, pela direção de busca sem rigidez.
    /// </summary>
    [Fact]
    public void Solver_iterativo_acusa_mecanismo()
    {
        var model = new StructuralModel();
        var mesh = SolidMesher.Box(model, V(0, 0, 0), V(2, 2, 1), 6, 6, 4, Iso(30e6, 0.2, 25));
        foreach (var n in mesh.Plane(2, 0))
        {
            model.AddSupport(Fix(n, uz: true));
        }

        var lc = new LoadCase("H", includeSelfWeight: true).Add(new NodalLoad(mesh.Grid[6, 6, 4], Fx: 100));
        Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, lc));
        var error = Assert.Throws<MechanismException>(() => LinearStaticAnalysis.Run(model, lc, EquationSolver.Iterative));
        Assert.Contains(error.DegreeOfFreedom, new[] { "Ux", "Uy" });
    }

    /// <summary>
    /// Rigidez geométrica dos sólidos: pilar em balanço de hexaedros comprimido no topo. Flambagem na carga de
    /// Euler, P = π²·E·I/(4·L²), e, em 2ª ordem com força lateral, flecha amplificada
    /// u = H·L³/(3EI)·3·(tan kL − kL)/(kL)³ (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., caps. 1 e 2).
    /// </summary>
    [Fact]
    public void Flambagem_e_segunda_ordem_em_pilar_de_solidos()
    {
        const double side = 0.2, height = 4, e = 2e7, lateral = 2;
        var model = new StructuralModel();
        var mesh = SolidMesher.Box(model, V(0, 0, 0), V(side, side, height), 1, 1, 20, Iso(e, 0));
        foreach (var n in mesh.Plane(2, 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        var inertia = Math.Pow(side, 4) / 12;
        var euler = Math.PI * Math.PI * e * inertia / (4 * height * height);
        var top = model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Single(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].Z - height) < 1e-9));
        LoadCase Case(double axial, double h) => new LoadCase("P")
            .Add(new SolidFaceLoad(top.Solid, top.Face, V(h / (side * side), 0, -axial / (side * side))));

        var buckling = BucklingAnalysis.Run(model, Case(100, 0));
        _out.WriteLine($"P crítico = {buckling.Modes[0].Factor * 100:F2} (Euler {euler:F2})");
        Near(euler, buckling.Modes[0].Factor * 100, relative: 0.015);

        var axialLoad = 0.4 * euler;
        var first = LinearStaticAnalysis.Run(model, Case(axialLoad, lateral));
        var second = PDeltaAnalysis.Run(model, Case(axialLoad, lateral));
        double Tip(AnalysisResult r) => mesh.Plane(2, 20).Average(n => r.Displacement(n.Id).Ux);
        var kl = Math.Sqrt(axialLoad / (e * inertia)) * height;
        var amplification = 3 * (Math.Tan(kl) - kl) / Math.Pow(kl, 3);
        _out.WriteLine($"amplificação = {Tip(second) / Tip(first):F4} (teoria {amplification:F4})");
        Near(amplification, Tip(second) / Tip(first), relative: 0.01);
        Assert.True(second.Equilibrium.IsSatisfied(1e-6));
    }

    /// <summary>
    /// Tensão dos sólidos na rigidez da análise modal: pilar em balanço de hexaedros comprimido com metade da carga
    /// crítica. A queda da 1ª frequência tem de ser a mesma do pilar modelado com barras (mesma seção, mesma carga),
    /// e fica perto de √(1 − P/P_cr) (Timoshenko, Young e Weaver, Vibration Problems in Engineering, 4ª ed.,
    /// vibração de barras com força axial).
    /// </summary>
    [Fact]
    public void Vibracao_de_pilar_de_solidos_comprimido()
    {
        const double side = 0.2, height = 4, e = 2e7, rho = 2.5;
        var inertia = Math.Pow(side, 4) / 12;
        var load = 0.5 * Math.PI * Math.PI * e * inertia / (4 * height * height);

        var solids = new StructuralModel();
        var mesh = SolidMesher.Box(solids, V(0, 0, 0), V(side, side, height), 1, 1, 20, Iso(e, 0, 0, rho));
        foreach (var n in mesh.Plane(2, 0))
        {
            solids.AddSupport(Fix(n, true, true, true));
        }

        var top = solids.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Single(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].Z - height) < 1e-9));
        var press = new LoadCase("P").Add(new SolidFaceLoad(top.Solid, top.Face, V(0, 0, -load / (side * side))));
        var free = ModalAnalysis.Run(solids, 1).Modes[0].Frequency;
        var loaded = ModalAnalysis.Run(solids, 1, new ModalOptions { StiffnessCase = press }).Modes[0].Frequency;

        var bars = new StructuralModel();
        var material = new Material("barra", e, 0, e / 2, 0, rho);
        var section = new Section("20x20", side * side, inertia, inertia, 2.25 * Math.Pow(side / 2, 4));
        var previous = bars.AddNode(1, 0, 0, 0);
        bars.AddSupport(Support.Fixed(previous));
        for (var i = 1; i <= 20; i++)
        {
            var node = bars.AddNode(i + 1, 0, 0, height * i / 20);
            bars.AddMember(new Member(i, previous, node, section, material));
            previous = node;
        }

        var barFree = ModalAnalysis.Run(bars, 1).Modes[0].Frequency;
        var barLoaded = ModalAnalysis.Run(bars, 1, new ModalOptions { StiffnessCase = new LoadCase("P").Add(new NodalLoad(previous, Fz: -load)) }).Modes[0].Frequency;
        _out.WriteLine($"sólidos: {free:F3} → {loaded:F3} Hz (razão {loaded / free:F4}); barras: {barFree:F3} → {barLoaded:F3} Hz (razão {barLoaded / barFree:F4}); √(1 − P/Pcr) = {Math.Sqrt(0.5):F4}");
        Near(barLoaded / barFree, loaded / free, relative: 5e-3);
        Near(Math.Sqrt(0.5), loaded / free, relative: 0.02);
        Near(barFree, free, relative: 0.02);
    }

    /// <summary>
    /// Sólidos em grandes deslocamentos, tração uniaxial com alongamento de 30% (ν = 0, material de Saint-Venant–
    /// Kirchhoff): força nominal P = A0·λ·E·(λ² − 1)/2 e tensão de Cauchy σ = λ·E·(λ² − 1)/2 (Bathe, Finite Element
    /// Procedures, 1996, cap. 6, barra na formulação lagrangiana total).
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra)]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    public void Solidos_em_grandes_deslocamentos_tracao_uniaxial(SolidMeshType type)
    {
        const double e = 1000, stretch = 1.3, side = 0.2;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(1, side, side), 4, 1, 1, Iso(e, 0), type);
        var lc = new LoadCase("puxa");
        foreach (var n in model.Nodes)
        {
            if (n.X == 0)
            {
                model.AddSupport(Fix(n, true, true, true));
            }
            else if (Math.Abs(n.X - 1) < 1e-9)
            {
                model.AddSupport(Fix(n, true, true, true));
                lc.Add(new SupportDisplacement(n, Ux: stretch - 1));
            }
        }

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 3)[^1];
        var expected = stretch * e * (stretch * stretch - 1) / 2;
        var pulled = model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9).Sum(n => last.Reactions[n.Id].Fx);
        Near(side * side * expected, pulled, relative: 1e-9);
        Near(-pulled, model.Nodes.Where(n => n.X == 0).Sum(n => last.Reactions[n.Id].Fx), relative: 1e-9);
        Near(expected, last.Solids[model.Solids.First().Id].Sx, relative: 1e-9);
    }

    /// <summary>
    /// Cubo unitário de um hexaedro (E = 200 000, ν = 0,3) comprimido por deslocamento imposto numa face, com as
    /// faces laterais livres: compressão uniaxial homogênea. Na lei de Saint-Venant–Kirchhoff S11 = E·E11, com
    /// E11 = (λ² − 1)/2 e o estiramento lateral λt² = 1 − 2ν·E11, e a tensão de Cauchy é σ11 = λ·E·E11/λt² (Bathe,
    /// Finite Element Procedures, 1996, cap. 6). A lei depende só de FᵀF: um estado invertido (λ &lt; 0) tem a mesma
    /// energia do estado espelhado (|λ|) e, sem verificação, o Newton convergia nele com a tensão de sinal trocado
    /// (achado 41 da auditoria: λ = −0,3 dava σ11 = +36 750). Agora o passo com det F abaixo de 10⁻³ num ponto de
    /// integração é recusado e, se nem reduzindo o passo der, a análise para dizendo o sólido e o ponto.
    /// </summary>
    [Fact]
    public void Solidos_em_grandes_deslocamentos_inversao_do_elemento_e_recusada()
    {
        const double e = 200000, nu = 0.3;
        (StructuralModel Model, LoadCase Load) Cube(double ux)
        {
            var model = new StructuralModel();
            SolidMesher.Box(model, V(0, 0, 0), V(1, 1, 1), 1, 1, 1, Iso(e, nu), SolidMeshType.Hexahedra);
            var lc = new LoadCase("comprime");
            foreach (var n in model.Nodes)
            {
                if (n.X == 0)
                {
                    // Face fixa só em X, mais o mínimo para impedir o movimento de corpo rígido.
                    model.AddSupport(Fix(n, ux: true, uy: n.Y == 0 && n.Z == 0 || n.Y == 0 && n.Z == 1, uz: n.Z == 0));
                }
                else
                {
                    model.AddSupport(Fix(n, ux: true));
                    lc.Add(new SupportDisplacement(n, Ux: ux));
                }
            }

            return (model, lc);
        }

        // Compressão moderada (λ = 0,9 e 0,6, perto do ponto limite λ = 1/√3): resultado de referência mantido.
        foreach (var lambda in new[] { 0.9, 0.6 })
        {
            var (model, lc) = Cube(lambda - 1);
            var last = LargeDisplacementAnalysis.Run(model, lc, steps: 8)[^1];
            var green = (lambda * lambda - 1) / 2;
            var lateral = 1 - 2 * nu * green;
            Near(lambda * e * green / lateral, last.Solids[model.Solids.First().Id].Sx, relative: 1e-8);
            Near(lambda * e * green, model.Nodes.Where(n => n.X == 1).Sum(n => last.Reactions[n.Id].Fx), relative: 1e-8);
        }

        // Atravessar det F = 0, em passos pequenos ou de uma vez: o passo é recusado com erro identificado.
        foreach (var steps in new[] { 13, 1 })
        {
            var (model, lc) = Cube(-1.3);
            var error = Assert.Throws<InvalidOperationException>(() => LargeDisplacementAnalysis.Run(model, lc, steps: steps));
            _out.WriteLine(error.Message);
            Assert.Contains($"sólido {model.Solids.First().Id}", error.Message);
            Assert.Contains("det F", error.Message);
        }
    }

    /// <summary>
    /// Balanço de sólidos com força na ponta em grandes deslocamentos, P·L²/(E·I) = 2: flecha w/L = 0,49346 e
    /// encurtamento da projeção u/L = 0,16064 (elástica; Mattiasson, "Numerical results from large deflection beam and
    /// frame problems analyzed by means of elliptic integrals", IJNME, vol. 17, p. 145–153, 1981). Os dois valores
    /// são recalculados no teste pela integração da equação da elástica. Tetraedros de 10 nós e hexaedros com
    /// modos incompatíveis, ν = 0.
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    [InlineData(SolidMeshType.Hexahedra)]
    public void Solidos_em_grandes_deslocamentos_balanco_com_forca_na_ponta(SolidMeshType type)
    {
        const double length = 1, side = 0.05, e = 1e7;
        var inertia = Math.Pow(side, 4) / 12;
        var load = 2 * e * inertia / (length * length);
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(length, side, side), 20, 1, 1, Iso(e, 0), type);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        var lc = new LoadCase("P");
        foreach (var (solid, face) in model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - length) < 1e-9))
            .Select(x => (x.Solid, x.Face)))
        {
            lc.Add(new SolidFaceLoad(solid, face, V(0, 0, -load / (side * side))));
        }

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 8)[^1];
        var tip = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToList();
        var w = -tip.Average(n => last.Displacements[n.Id].Uz);
        var u = -tip.Average(n => last.Displacements[n.Id].Ux);
        // Referência calculada aqui mesmo, sem depender de valor tabelado: elástica θ″ = −α·cos θ, θ(0) = 0,
        // θ′(1) = 0, por Runge-Kutta com tiro na curvatura do engaste.
        static (double W, double U, double End) Elastica(double alpha, double curvature)
        {
            const int n = 4000;
            double h = 1.0 / n, theta = 0, rate = curvature, wSum = 0, xSum = 0;
            for (var i = 0; i < n; i++)
            {
                double k1t = rate, k1r = -alpha * Math.Cos(theta);
                double k2t = rate + h / 2 * k1r, k2r = -alpha * Math.Cos(theta + h / 2 * k1t);
                double k3t = rate + h / 2 * k2r, k3r = -alpha * Math.Cos(theta + h / 2 * k2t);
                double k4t = rate + h * k3r, k4r = -alpha * Math.Cos(theta + h * k3t);
                var middle = theta + h / 2 * k1t + h * h / 8 * k1r;
                var next = theta + h / 6 * (k1t + 2 * k2t + 2 * k3t + k4t);
                // Simpson em cada passo para as projeções.
                wSum += h / 6 * (Math.Sin(theta) + 4 * Math.Sin(middle) + Math.Sin(next));
                xSum += h / 6 * (Math.Cos(theta) + 4 * Math.Cos(middle) + Math.Cos(next));
                rate += h / 6 * (k1r + 2 * k2r + 2 * k3r + k4r);
                theta = next;
            }

            return (wSum, 1 - xSum, rate);
        }

        double low = 0, high = 2;
        for (var it = 0; it < 100; it++)
        {
            var mid = 0.5 * (low + high);
            if (Elastica(2, mid).End < 0)
            {
                low = mid;
            }
            else
            {
                high = mid;
            }
        }

        var (wExact, uExact, _) = Elastica(2, 0.5 * (low + high));
        Near(0.49346, wExact, relative: 1e-4);
        Near(0.16064, uExact, relative: 1e-4);
        _out.WriteLine($"balanço de sólidos ({type}): w/L = {w / length:F4} (0,4935); u/L = {u / length:F4} (0,1606)");
        Near(wExact, w / length, relative: 0.02);
        Near(uExact, u / length, relative: 0.03);
    }

    /// <summary>
    /// Pressão em face de sólido, seguidora e de direção fixa: anel fino de hexaedros (ν = 0) com pressão interna.
    /// Com a pressão seguidora, o equilíbrio na posição deformada dá σ·t = p·r e, no material de Saint-Venant–
    /// Kirchhoff, λ² = 1 + 2·p·R/(E·t), com λ = r/R. Com a pressão de direção e área fixas, λ·(λ² − 1)/2 = p·R/(E·t).
    /// Com pressão pequena as duas dão o resultado linear, Δr = p·R²/(E·t).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Pressao_em_face_de_solido_seguidora_e_fixa(bool follower)
    {
        const double radius = 2, t = 0.01, e = 1e6, width = 0.1, ratio = 0.2;
        const int n = 24;
        double inner = radius - t / 2, outer = radius + t / 2;
        var p = ratio * e * t / inner;
        var model = new StructuralModel();
        var mat = Iso(e, 0);
        var nodes = new Node[n + 1, 2, 2];
        var id = 0;
        for (var i = 0; i <= n; i++)
        {
            var angle = Math.PI / 2 * i / n;
            for (var k = 0; k < 2; k++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var r = j == 0 ? inner : outer;
                    nodes[i, j, k] = model.AddNode(++id, r * Math.Cos(angle), r * Math.Sin(angle), width * k);
                    model.AddSupport(Fix(nodes[i, j, k], ux: i == n, uy: i == 0, uz: true));
                }
            }
        }

        var lc = new LoadCase("pressão");
        var small = new LoadCase("pressão pequena");
        for (var i = 0; i < n; i++)
        {
            var solid = model.AddSolid(new SolidElement(
                i + 1,
                new[]
                {
                    nodes[i, 0, 0], nodes[i, 1, 0], nodes[i + 1, 1, 0], nodes[i + 1, 0, 0],
                    nodes[i, 0, 1], nodes[i, 1, 1], nodes[i + 1, 1, 1], nodes[i + 1, 0, 1],
                },
                mat));
            lc.Add(new SolidPressure(solid, 5, p) { Follower = follower });
            small.Add(new SolidPressure(solid, 5, 1e-6 * p) { Follower = follower });
        }

        var linear = LinearStaticAnalysis.Run(model, small).Displacement(nodes[0, 0, 0].Id).Ux;
        Near(1e-6 * p * inner * radius / (e * t), linear, relative: 5e-3);
        Near(linear, LargeDisplacementAnalysis.Run(model, small, steps: 1)[^1].Displacements[nodes[0, 0, 0].Id].Ux, relative: 1e-4);

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 6)[^1];
        var stretch = 1 + last.Displacements[nodes[0, 0, 0].Id].Ux / inner;
        double expected;
        if (follower)
        {
            expected = Math.Sqrt(1 + 2 * ratio);
        }
        else
        {
            // λ·(λ² − 1)/2 = razão, por bissecção.
            double lo = 1, hi = 2;
            for (var it = 0; it < 100; it++)
            {
                var mid = 0.5 * (lo + hi);
                if (mid * (mid * mid - 1) / 2 < ratio)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            expected = 0.5 * (lo + hi);
        }

        _out.WriteLine($"anel de sólidos com pressão {(follower ? "seguidora" : "fixa")}: λ = {stretch:F5} (teoria {expected:F5})");
        Near(expected, stretch, relative: 4e-3);
    }

    /// <summary>
    /// Plasticidade de von Mises em sólidos, tração uniaxial com encruamento (ν = 0,3, laterais livres): depois do
    /// escoamento, ε = σ/E + (σ − σy)/H na direção da carga e −ν·σ/E − (σ − σy)/(2·H) nas laterais (escoamento a
    /// volume constante); descarregando, fica a deformação plástica (σ − σy)/H (Simo e Hughes, Computational
    /// Inelasticity, 1998, cap. 3; Hill, The Mathematical Theory of Plasticity, 1950, cap. 2).
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra)]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    public void Plasticidade_em_solidos_tracao_uniaxial(SolidMeshType type)
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, hardening = 2e6, stress = 1.4 * fy, side = 0.2;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(1, side, side), 3, 1, 1, Iso(e, nu), type);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, n.Y == 0, n.Z == 0));
        }

        var lc = new LoadCase("tração");
        foreach (var (solid, face) in model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - 1) < 1e-9))
            .Select(x => (x.Solid, x.Face)))
        {
            lc.Add(new SolidFaceLoad(solid, face, V(stress, 0, 0)));
        }

        var law = model.Solids.ToDictionary(so => so, _ => new SolidPlasticMaterial(fy, hardening));
        var steps = SolidPlasticityAnalysis.Run(model, lc, law, steps: 7, path: new[] { 1.0, 0.0 });
        var corner = model.Nodes.Single(n => Math.Abs(n.X - 1) < 1e-9 && Math.Abs(n.Y - side) < 1e-9 && Math.Abs(n.Z - side) < 1e-9);
        var loaded = steps[6];
        var plastic = (stress - fy) / hardening;
        Near(stress / e + plastic, loaded.Displacements[corner.Id].Ux, relative: 1e-7);
        Near((-nu * stress / e - plastic / 2) * side, loaded.Displacements[corner.Id].Uy, relative: 1e-7);
        Near(stress, loaded.Stresses[model.Solids.First().Id].Sx, relative: 1e-7);
        Near(plastic, loaded.PlasticStrains[model.Solids.First().Id], relative: 1e-7);
        Near(-stress * side * side, model.Nodes.Where(n => n.X == 0).Sum(n => loaded.Reactions[n.Id].Fx), relative: 1e-8);
        // Passo ainda elástico e descarga total.
        Near(4.0 / 7 * stress / e, steps[3].Displacements[corner.Id].Ux, relative: 1e-9);
        Near(plastic, steps[^1].Displacements[corner.Id].Ux, relative: 1e-6);
        Near(0, steps[^1].Stresses[model.Solids.First().Id].Sx, absolute: 1e-6 * stress);
    }

    /// <summary>
    /// Flexão pura elastoplástica de uma viga de tetraedros de 10 nós (patamar perfeito, ν = 0): com M = 1,35·My a
    /// curvatura é κy/√(3 − 2·M/My), e a flecha da ponta do balanço, κ·L²/2 (Hibbeler, Resistência dos Materiais,
    /// 7ª ed., seção 6.10, flexão inelástica da seção retangular). O momento é aplicado por trações na face da ponta,
    /// uniformes em cada camada de elementos.
    /// </summary>
    [Fact]
    public void Plasticidade_em_solidos_flexao_pura()
    {
        const double e = 200e6, fy = 250e3, length = 1.0, width = 0.04, height = 0.2, ratio = 1.35;
        const int layers = 8;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(length, width, height), 10, 1, layers, Iso(e, 0), SolidMeshType.QuadraticTetrahedra);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, true, true));
        }

        // Trações lineares na altura (por camada), escaladas para dar exatamente o momento desejado.
        var faces = model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - length) < 1e-9))
            .ToList();
        var yieldMoment = fy * width * height * height / 6;
        var layer = height / layers;
        var unit = Enumerable.Range(0, layers).Sum(i =>
        {
            var z = (i + 0.5) * layer - height / 2;
            return z * z * width * layer;
        });
        var lc = new LoadCase("momento");
        foreach (var (solid, face, nodes) in faces)
        {
            var z = Math.Floor(nodes.Take(3).Average(i => solid.Nodes[i].Z) / layer) * layer + layer / 2 - height / 2;
            lc.Add(new SolidFaceLoad(solid, face, V(-ratio * yieldMoment * z / unit, 0, 0)));
        }

        var law = model.Solids.ToDictionary(so => so, _ => new SolidPlasticMaterial(fy));
        var steps = SolidPlasticityAnalysis.Run(model, lc, law, steps: 12);
        var tip = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9 && Math.Abs(n.Z - height / 2) < 1e-9).Average(n => steps[^1].Displacements[n.Id].Uz);
        var elasticTip = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9 && Math.Abs(n.Z - height / 2) < 1e-9).Average(n => steps[3].Displacements[n.Id].Uz);
        var yieldCurvature = 2 * fy / (e * height);
        var expected = yieldCurvature / Math.Sqrt(3 - 2 * ratio) * length * length / 2;
        _out.WriteLine($"flexão elastoplástica: flecha {Math.Abs(tip):E4} (teoria {expected:E4}); no passo elástico {Math.Abs(elasticTip):E4} ({0.45 * yieldCurvature * length * length / 2:E4})");
        Near(0.45 * yieldCurvature * length * length / 2, Math.Abs(elasticTip), relative: 0.02);
        Near(expected, Math.Abs(tip), relative: 0.05);

        // A mesma viga na análise de grandes deslocamentos com plasticidade: com a flecha de 1% do vão, o resultado
        // tem de ser o da análise de pequenos deslocamentos.
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 12, solidMaterials: law)[^1];
        var largeTip = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9 && Math.Abs(n.Z - height / 2) < 1e-9).Average(n => large.Displacements[n.Id].Uz);
        _out.WriteLine($"  em grandes deslocamentos: {Math.Abs(largeTip):E4}");
        Near(tip, largeTip, relative: 5e-3);
    }

    /// <summary>
    /// Plasticidade com grandes deslocamentos (formulação lagrangiana total, deformação de Green E e 2ª tensão de
    /// Piola-Kirchhoff S): barra tracionada com encruamento, laterais livres. Na direção da carga S = σy + H·Ep e
    /// E = S/E0 + (S − σy)/H; o alongamento é λ = √(1 + 2E) e a força nominal, P = A0·λ·S (Bathe, Finite Element
    /// Procedures, 1996, cap. 6). Dada a força, S sai dessa equação.
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra)]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    public void Plasticidade_em_solidos_com_grandes_deslocamentos(SolidMeshType type)
    {
        const double e = 200e6, nu = 0.3, fy = 250e3, hardening = 2e6, traction = 1.5 * fy, side = 0.2;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(1, side, side), 3, 1, 1, Iso(e, nu), type);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, n.Y == 0, n.Z == 0));
        }

        var lc = new LoadCase("tração");
        foreach (var (solid, face) in model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - 1) < 1e-9))
            .Select(x => (x.Solid, x.Face)))
        {
            lc.Add(new SolidFaceLoad(solid, face, V(traction, 0, 0)));
        }

        var law = model.Solids.ToDictionary(so => so, _ => new SolidPlasticMaterial(fy, hardening));
        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 6, solidMaterials: law)[^1];

        double Strain(double s) => s / e + (s - fy) / hardening;
        double lo = fy, hi = traction;
        for (var i = 0; i < 200; i++)
        {
            var mid = 0.5 * (lo + hi);
            if (Math.Sqrt(1 + 2 * Strain(mid)) * mid < traction)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var stretch = Math.Sqrt(1 + 2 * Strain(lo));
        var corner = model.Nodes.Single(n => Math.Abs(n.X - 1) < 1e-9 && Math.Abs(n.Y - side) < 1e-9 && Math.Abs(n.Z - side) < 1e-9);
        // Lateral: Ep = −(S − σy)/(2H) (volume constante) e a parcela elástica −ν·S/E0.
        var lateral = Math.Sqrt(1 + 2 * (-nu * lo / e - (lo - fy) / (2 * hardening)));
        _out.WriteLine($"{type}: alongamento {1 + last.Displacements[corner.Id].Ux:F6} ({stretch:F6}); lateral {1 + last.Displacements[corner.Id].Uy / side:F6} ({lateral:F6})");
        Assert.True(stretch > 1.05);
        Near(stretch - 1, last.Displacements[corner.Id].Ux, relative: 1e-6);
        Near((lateral - 1) * side, last.Displacements[corner.Id].Uy, relative: 1e-6);
        Near(-traction * side * side, model.Nodes.Where(n => n.X == 0).Sum(n => last.Reactions[n.Id].Fx), relative: 1e-8);
        // Tensão de Cauchy: σ = λ²·S/J, com J = λ·λ_lateral².
        Near(stretch * lo / (lateral * lateral), last.Solids[model.Solids.First().Id].Sx, relative: 1e-6);
    }

    /// <summary>
    /// Drucker–Prager ajustado às resistências uniaxiais fc e ft (α·I1 + √J2 = k). (1) Sem confinamento o material
    /// aguenta até ft na tração e até fc na compressão, e não além. (2) Tração com as laterais impedidas (estado
    /// axissimétrico, direção do escoamento constante): depois do escoamento a tensão fica sobre o cone,
    /// σ_l = [k − σ_a·(α + 1/√3)]/(2α − 1/√3); a deformação plástica é λ·(1/√3 + β) na direção da carga e
    /// λ·(β − 1/(2√3)) nas laterais, com β = ψ·α, e λ sai de a deformação lateral total ser nula (Chen, Plasticity
    /// in Reinforced Concrete, 1982, cap. 6; de Souza Neto, Perić e Owen, Computational Methods for Plasticity,
    /// 2008, cap. 8; citados de memória).
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.Hexahedra, 1.0)]
    [InlineData(SolidMeshType.QuadraticTetrahedra, 1.0)]
    [InlineData(SolidMeshType.LinearTetrahedra, 0.8)]
    public void Drucker_Prager_resistencias_uniaxiais_e_tracao_confinada(SolidMeshType type, double dilatancy)
    {
        const double e = 30e6, nu = 0.2, fc = 30e3, ft = 3e3, side = 0.2;
        var law = SolidPlasticMaterial.DruckerPrager(fc, ft, dilatancy);

        (StructuralModel Model, LoadCase Load, Dictionary<SolidElement, SolidPlasticMaterial> Law) Bar(double traction, bool confined)
        {
            var model = new StructuralModel();
            SolidMesher.Box(model, V(0, 0, 0), V(1, side, side), 2, 1, 1, Iso(e, nu), type);
            foreach (var n in model.Nodes)
            {
                model.AddSupport(Fix(n, n.X == 0, confined || (n.X == 0 && n.Y == 0), confined || (n.X == 0 && n.Z == 0)));
            }

            var lc = new LoadCase("axial");
            foreach (var (solid, face) in model.Solids
                .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
                .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - 1) < 1e-9))
                .Select(x => (x.Solid, x.Face)))
            {
                lc.Add(new SolidFaceLoad(solid, face, V(traction, 0, 0)));
            }

            return (model, lc, model.Solids.ToDictionary(so => so, _ => law));
        }

        double Tip(StructuralModel model, SolidPlasticStep step) => model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9).Average(n => step.Displacements[n.Id].Ux);

        // (1) Resistências uniaxiais: 99% passa e continua elástico; 101% não tem equilíbrio.
        foreach (var strength in new[] { ft, -fc })
        {
            var (below, lcBelow, lawBelow) = Bar(0.99 * strength, confined: false);
            var ok = SolidPlasticityAnalysis.Run(below, lcBelow, lawBelow, steps: 2)[^1];
            Near(0.99 * strength / e, Tip(below, ok), relative: 1e-8);
            Near(0, ok.PlasticStrains[below.Solids.First().Id], absolute: 1e-15);
            var (above, lcAbove, lawAbove) = Bar(1.01 * strength, confined: false);
            Assert.ThrowsAny<Exception>(() => SolidPlasticityAnalysis.Run(above, lcAbove, lawAbove, steps: 2));
        }

        // (2) Tração confinada até 1,5 vez a tensão de escoamento desse estado.
        var alpha = (fc - ft) / (Math.Sqrt(3) * (fc + ft));
        var k = 2 * fc * ft / (Math.Sqrt(3) * (fc + ft));
        var beta = dilatancy * alpha;
        var root = 1 / Math.Sqrt(3);
        var elasticLateral = nu / (1 - nu);
        var onset = k / (alpha * (1 + 2 * elasticLateral) + root * (1 - elasticLateral));
        var axial = 1.5 * onset;
        var lateral = (k - axial * (alpha + root)) / (2 * alpha - root);
        var multiplier = -(lateral * (1 - nu) - nu * axial) / e / (beta - root / 2);
        var strain = multiplier * (root + beta) + (axial - 2 * nu * lateral) / e;
        Assert.True(multiplier > 0);

        var (model, lc, laws) = Bar(axial, confined: true);
        var steps = SolidPlasticityAnalysis.Run(model, lc, laws, steps: 6);
        var last = steps[^1];
        var id = model.Solids.First().Id;
        _out.WriteLine($"{type}, ψ = {dilatancy}: início do escoamento {onset:F2}; deformação {Tip(model, last):E6} ({strain:E6}); tensão lateral {last.Stresses[id].Sy:F3} ({lateral:F3})");
        // Primeiro passo (um sexto da carga, um quarto da de escoamento): ainda elástico.
        Near(axial / 6 / e * (1 - 2 * nu * elasticLateral), Tip(model, steps[0]), relative: 1e-8);
        Near(strain, Tip(model, last), relative: 1e-6);
        Near(axial, last.Stresses[id].Sx, relative: 1e-7);
        Near(lateral, last.Stresses[id].Sy, relative: 1e-6);
        Near(lateral, last.Stresses[id].Sz, relative: 1e-6);
        Assert.True(Tip(model, last) > 1.2 * axial / e * (1 - 2 * nu * elasticLateral));
    }

    /// <summary>
    /// Drucker–Prager com encruamento e com amolecimento da coesão, na tração com as laterais impedidas (estado
    /// axissimétrico): k = k0 + h·λ, com h = H·(α + 1/√3)·(1/√3 + β) e H = dft/dεp da tração uniaxial. As duas
    /// incógnitas (tensão lateral e multiplicador plástico) saem de duas equações lineares: a do cone,
    /// α·(σa + 2σl) + (σa − σl)/√3 = k0 + h·λ, e a de a deformação lateral total ser nula.
    /// </summary>
    [Theory]
    [InlineData(4e6)]
    [InlineData(-1.5e6)]
    public void Drucker_Prager_com_encruamento_e_com_amolecimento(double hardening)
    {
        const double e = 30e6, nu = 0.2, fc = 30e3, ft = 3e3, side = 0.2;
        var law = SolidPlasticMaterial.DruckerPrager(fc, ft, hardeningModulus: hardening);
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(1, side, side), 2, 1, 1, Iso(e, nu), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes)
        {
            model.AddSupport(Fix(n, n.X == 0, true, true));
        }

        var alpha = (fc - ft) / (Math.Sqrt(3) * (fc + ft));
        var k0 = 2 * fc * ft / (Math.Sqrt(3) * (fc + ft));
        var root = 1 / Math.Sqrt(3);
        var h = hardening * (alpha + root) * (root + alpha);
        var elasticLateral = nu / (1 - nu);
        var onset = k0 / (alpha * (1 + 2 * elasticLateral) + root * (1 - elasticLateral));
        var axial = 1.4 * onset;
        // [2α − 1/√3, −h; (1 − ν)/E, α − 1/(2√3)]·[σl; λ] = [k0 − σa·(α + 1/√3); ν·σa/E].
        double a11 = 2 * alpha - root, a12 = -h, a21 = (1 - nu) / e, a22 = alpha - root / 2;
        double b1 = k0 - axial * (alpha + root), b2 = nu * axial / e;
        var det = a11 * a22 - a12 * a21;
        var lateral = (b1 * a22 - a12 * b2) / det;
        var multiplier = (a11 * b2 - a21 * b1) / det;
        var strain = multiplier * (root + alpha) + (axial - 2 * nu * lateral) / e;
        Assert.True(multiplier > 0);

        var lc = new LoadCase("axial");
        foreach (var (solid, face) in model.Solids
            .SelectMany(s => s.Faces.Select((f, i) => (Solid: s, Face: i, Nodes: f)))
            .Where(x => x.Nodes.All(i => Math.Abs(x.Solid.Nodes[i].X - 1) < 1e-9))
            .Select(x => (x.Solid, x.Face)))
        {
            lc.Add(new SolidFaceLoad(solid, face, V(axial, 0, 0)));
        }

        var last = SolidPlasticityAnalysis.Run(model, lc, model.Solids.ToDictionary(so => so, _ => law), steps: 7)[^1];
        var tip = model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9).Average(n => last.Displacements[n.Id].Ux);
        var id = model.Solids.First().Id;
        _out.WriteLine($"H = {hardening:E1}: deformação {tip:E6} ({strain:E6}); tensão lateral {last.Stresses[id].Sy:F3} ({lateral:F3}); coesão {(k0 + h * multiplier) / k0:F4}·k0");
        Near(strain, tip, relative: 1e-6);
        Near(lateral, last.Stresses[id].Sy, relative: 1e-6);
        Assert.True(hardening > 0 ? k0 + h * multiplier > 1.02 * k0 : k0 + h * multiplier < 0.98 * k0);
    }

    /// <summary>
    /// Sólido plástico junto com ligação não linear, na mesma análise: barra de sólidos (von Mises com encruamento,
    /// ν = 0) puxada através de uma mola elastoplástica em série. Com a força F em toda a cadeia, o alongamento da
    /// barra é F/(E·A) + (F/A − σy)/H e a deformação da mola é Fy/k + (F − Fy)/(r·k); o deslocamento do ponto de
    /// carga é a soma.
    /// </summary>
    [Fact]
    public void Solido_plastico_em_serie_com_ligacao_elastoplastica()
    {
        const double e = 200e6, fy = 250e3, hardening = 4e6, side = 0.1, stiffness = 4e5, linkYield = 1500, ratio = 0.25, force = 3200;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(1, side, side), 2, 1, 1, Iso(e, 0), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, n.Y == 0, n.Z == 0));
        }

        var face = model.Nodes.Where(n => Math.Abs(n.X - 1) < 1e-9).ToArray();
        model.AddEqualConstraint("face", new[] { true, false, false, false, false, false }, face);
        var pull = model.AddNode(9000, 1.5, 0, 0);
        model.AddSupport(new Support(pull, new[] { false, true, true, true, true, true }));
        var link = new NonlinearLink(face[0], pull, V(1, 0, 0), LinkLaw.Plastic(stiffness, linkYield, ratio));
        var lc = new LoadCase("F").Add(new NodalLoad(pull, Fx: force));
        var law = model.Solids.ToDictionary(so => so, _ => new SolidPlasticMaterial(fy, hardening));

        var last = NonlinearLinkAnalysis.RunStatic(model, lc, new[] { link }, steps: 8, solidMaterials: law)[^1];

        var area = side * side;
        var stress = force / area;
        Assert.True(stress > fy && force > linkYield);
        var bar = stress / e + (stress - fy) / hardening;
        var spring = linkYield / stiffness + (force - linkYield) / (ratio * stiffness);
        _out.WriteLine($"sólido + ligação: barra {last.State.Displacement(face[0].Id).Ux:E6} ({bar:E6}); mola {last.Links[0].Deformation:E6} ({spring:E6})");
        Near(bar, last.State.Displacement(face[0].Id).Ux, relative: 1e-7);
        Near(spring, last.Links[0].Deformation, relative: 1e-7);
        Near(bar + spring, last.State.Displacement(pull.Id).Ux, relative: 1e-7);
        Near(stress, last.SolidStresses[model.Solids.First().Id].Sx, relative: 1e-7);
        Near(-force, model.Nodes.Where(n => n.X == 0).Sum(n => last.Reactions![n.Id].Fx), relative: 1e-7);
    }

    /// <summary>
    /// Drucker–Prager com amolecimento regularizado pela energia de fratura: um cubo de lado h puxado por
    /// deslocamento imposto. Com o módulo de amolecimento −ft²·h/(2·Gf), depois do pico a tensão é
    /// σ = (2·Gf/ft − u)/(2·Gf/ft² − h/E), e no fim da queda o deslocamento é 2·Gf/ft para qualquer h (Bažant e Oh,
    /// 1983, citado de memória). Cubos de 0,1 m e de 0,25 m.
    /// </summary>
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.25)]
    public void Drucker_Prager_com_energia_de_fratura(double side)
    {
        const double e = 30e6, nu = 0.2, fc = 30e3, ft = 3e3, gf = 0.1;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(side, side, side), 1, 1, 1, Iso(e, nu), SolidMeshType.Hexahedra);
        var lc = new LoadCase("u");
        const double reach = 1.8 * gf / ft;
        foreach (var n in model.Nodes)
        {
            var far = Math.Abs(n.X - side) < 1e-9;
            model.AddSupport(Fix(n, n.X == 0 || far, n.X == 0 && n.Y == 0, n.X == 0 && n.Z == 0));
            if (far)
            {
                lc.Add(new SupportDisplacement(n, Ux: reach));
            }
        }

        var law = SolidPlasticMaterial.DruckerPrager(fc, ft, residualStrength: 0) with { FractureEnergy = gf };
        var steps = LargeDisplacementAnalysis.Run(model, lc, steps: 36, solidMaterials: model.Solids.ToDictionary(so => so, _ => law));
        double Stress(int i) => -model.Nodes.Where(n => n.X == 0).Sum(n => steps[i].Reactions[n.Id].Fx) / (side * side);
        double Expected(double u) => (2 * gf / ft - u) / (2 * gf / (ft * ft) - side / e);
        var checkedSteps = 0;
        for (var i = 0; i < steps.Count; i++)
        {
            var u = (i + 1) * reach / steps.Count;
            if (u > 1.5 * side * ft / e && u < 1.9 * gf / ft)
            {
                Near(Expected(u), Stress(i), relative: 2e-3, absolute: 2e-3 * ft);
                checkedSteps++;
            }
        }

        _out.WriteLine($"cubo de {side} m: tensão a meio da queda {Stress(steps.Count / 2 - 1):F1} (fórmula {Expected(reach / 2):F1})");
        Assert.True(checkedSteps > 10);
    }

    /// <summary>
    /// Sólido plástico no histórico no tempo: barra de um hexaedro, sem massa própria, tracionada por força em degrau
    /// com a massa na face da ponta (só na direção da força), Von Mises perfeito: oscilador elastoplástico de rigidez
    /// E·A/L e resistência fy·A. Com F0 = 0,75·R o deslocamento máximo é u_y·R/(2·(R − F0)) = 2·u_y (Biggs,
    /// Introduction to Structural Dynamics, 1964, cap. 2).
    /// </summary>
    [Fact]
    public void Solido_plastico_no_historico_no_tempo()
    {
        const double e = 200e6, fy = 250e3, side = 0.1, length = 1, mass = 400;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(length, side, side), 1, 1, 1, Iso(e, 0), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes.Where(n => n.X == 0))
        {
            model.AddSupport(Fix(n, true, n.Y == 0, n.Z == 0));
        }

        var face = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var area = side * side;
        var k = e * area / length;
        var resistance = fy * area;
        var load = 0.75 * resistance;
        var lc = new LoadCase("F");
        foreach (var n in face)
        {
            lc.Add(new NodalLoad(n, Fx: load / face.Length));
        }

        var period = 2 * Math.PI * Math.Sqrt(mass / k);
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model, new TimeHistoryOptions { TimeStep = period / 400, Duration = 1.5 * period, Load = lc }, Array.Empty<NonlinearLink>(),
            new ModalOptions { MaterialMass = false, NodalMasses = face.Select(n => new NodalMass(n, mass / face.Length) { Y = 0, Z = 0 }).ToArray() },
            solidMaterials: model.Solids.ToDictionary(so => so, _ => new SolidPlasticMaterial(fy)));
        var peak = history.Displacement(face[0], 0).Max();
        var expected = resistance / k * resistance / (2 * (resistance - load));
        _out.WriteLine($"sólido no histórico: deslocamento máximo {peak:E5} (fechada {expected:E5})");
        Near(expected, peak, relative: 5e-3);
    }

    /// <summary>
    /// Fissura distribuída de direção fixa, na lei do material: cisalhamento puro γ (ν = 0). A maior tensão principal
    /// é τ, a 45°; a fissura nasce com τ = ft e fica nesse eixo. Depois, nos eixos da fissura ε_nn = γ/2 e
    /// ε_tt = −γ/2: σ_nn segue o amolecimento (σ = ft·(1 − ε/Δ)/(1 − εt/Δ), Δ = 2Gf/(ft·h)) e σ_tt = −E·γ/2 (compressão elástica), logo τ = (σ_nn − σ_tt)/2 e
    /// σx = σy = (σ_nn + σ_tt)/2 (transformação de tensões, Hibbeler, Resistência dos Materiais, 7ª ed., seção 9.2).
    /// </summary>
    [Fact]
    public void Fissura_fixa_no_cisalhamento_puro()
    {
        const double e = 30e6, ft = 3e3, gf = 0.1, h = 0.1;
        var law = SolidPlasticMaterial.SmearedCrack(30e3, ft, gf) with { CharacteristicLength = h };
        var committed = new double[law.StateSize];
        double et = ft / e, delta = 2 * gf / (ft * h);
        double Soft(double x) => x <= et ? e * x : Math.Max(ft * (1 - x / delta) / (1 - et / delta), 0);
        foreach (var gamma in new[] { 0.5 * 2 * et, 1.5 * 2 * et, 3 * 2 * et, 0.5 * (et + delta) * 2, 1.2 * delta * 2 })
        {
            var state = new double[law.StateSize];
            var (stress, _) = SolidMatrices.ConstitutiveUpdate(new[] { 0, 0, 0, gamma, 0, 0 }, committed, state, law, e, 0);
            var nn = Soft(gamma / 2);
            var tt = -e * gamma / 2;
            var tau = gamma <= 2 * et ? e / 2 * gamma : (nn - tt) / 2;
            var normal = gamma <= 2 * et ? 0 : (nn + tt) / 2;
            _out.WriteLine($"γ = {gamma:E3}: τ {stress[3]:F2} ({tau:F2}), σx {stress[0]:F2} ({normal:F2}), normal da fissura ({state[0]:F4}, {state[1]:F4}, {state[2]:F4})");
            Near(tau, stress[3], relative: 1e-6);
            Near(normal, stress[0], absolute: 1e-6 * ft);
            Near(normal, stress[1], absolute: 1e-6 * ft);
            if (gamma > 2 * et)
            {
                Near(1 / Math.Sqrt(2), Math.Abs(state[0]), relative: 1e-9);
                Near(1 / Math.Sqrt(2), Math.Abs(state[1]), relative: 1e-9);
                committed = state;
            }
        }
    }

    /// <summary>
    /// Fissura fixa num tirante de concreto simples (ν = 0) com controle de deslocamento e a primeira camada de
    /// elementos 5% mais fraca: a fissura se concentra nela (faixa de tamanho h) e o resto descarrega. Com amolecimento
    /// linear da abertura e energia Gf na faixa, u = L·σ/E + (2Gf/ft)·(1 − σ/ft), sem h (Bažant e Oh, "Crack band theory
    /// for fracture of concrete", Materials and Structures, 1983): malhas de cubos de 0,1 m e de 0,05 m dão a mesma
    /// curva no ramo descendente.
    /// </summary>
    [Theory]
    [InlineData(0.1)]
    [InlineData(0.05)]
    public void Fissura_fixa_no_tirante_regularizada(double size)
    {
        const double e = 30e6, ft = 3e3, gf = 0.1, length = 0.4, side = 0.1;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(length, side, side), (int)Math.Round(length / size), (int)Math.Round(side / size), (int)Math.Round(side / size),
            Iso(e, 0), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes.Where(n => n.X < 1e-9))
        {
            model.AddSupport(Fix(n, true, n.Y < 1e-9, n.Z < 1e-9));
        }

        var face = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var lc = new LoadCase("P");
        foreach (var n in face)
        {
            // Forças proporcionais à área de influência de cada nó: σ = λ.
            var wy = n.Y < 1e-9 || n.Y > side - 1e-9 ? 0.5 : 1;
            var wz = n.Z < 1e-9 || n.Z > side - 1e-9 ? 0.5 : 1;
            lc.Add(new NodalLoad(n, Fx: wy * wz * size * size));
        }

        var weak = 0.95 * ft;
        var materials = model.Solids.ToDictionary(so => so, so =>
            so.Nodes.Max(n => n.X) <= size + 1e-9 ? SolidPlasticMaterial.SmearedCrack(30e3, weak, gf) : SolidPlasticMaterial.SmearedCrack(30e3, ft, gf));
        var corner = face.First(n => n.Y < 1e-9 && n.Z < 1e-9);
        var steps = SolidPlasticityAnalysis.Run(model, lc, materials, steps: 40, control: (corner, 0, 1.2e-4));
        double Displacement(double sigma) => length * sigma / e + 2 * gf / weak * (1 - sigma / weak);
        var peak = steps.Max(st => st.LoadFactor);
        _out.WriteLine($"cubos de {size} m: pico {peak:F1} kPa (ft da camada fraca {weak:F0})");
        Assert.True(peak <= weak * (1 + 1e-9));
        var checkedPoints = 0;
        foreach (var st in steps.Where(st => st.LoadFactor < 0.9 * weak && st.LoadFactor > 1e-6 * weak && st.Displacements[corner.Id].Ux > weak * length / e))
        {
            var u = st.Displacements[corner.Id].Ux;
            _out.WriteLine($"  u = {u:E4}: σ = {st.LoadFactor:F2} (fechada {Displacement(st.LoadFactor):E4} para esse σ)");
            Near(Displacement(st.LoadFactor), u, relative: 2e-3);
            checkedPoints++;
        }

        Assert.True(checkedPoints >= 10, "O ramo descendente precisa ter pontos.");

        // Depois que a faixa abre por inteiro (u > 2·Gf/ft' + L·0) a tangente é singular (o trecho além da fissura fica
        // solto); o controle por deslocamento segue com o sistema com borda e a força é nula.
        var separated = steps.Where(st => st.Displacements[corner.Id].Ux > 1.05 * 2 * gf / weak).ToList();
        Assert.True(separated.Count >= 5, "Faltam passos depois da separação.");
        Assert.All(separated, st => Assert.True(Math.Abs(st.LoadFactor) <= 1e-6 * weak, $"σ = {st.LoadFactor} depois da separação."));
    }

    /// <summary>
    /// Teste de Willam (Willam, Pramono e Sture, "Fundamental issues of smeared crack models", SEM-RILEM, 1987; Rots e
    /// Blaauwendraad, Heron, 1989), ν = 0, estado plano: tração em x até fissurar, depois Δεx : Δεy : Δγxy =
    /// 0,5 : 0,75 : 1, que gira as direções principais. Na fissura girante a tensão é coaxial com a deformação e cada
    /// tensão principal segue a lei uniaxial da deformação principal (com a história por eixo): σ1 = ft·(1 − ε/Δ)/(1 −
    /// εt/Δ) no ramo descendente e a maior tensão principal nunca passa de ft. Na fissura fixa com β = 0,2 o cortante
    /// retido nos eixos da fissura faz a maior tensão principal subir acima de ft (travamento de tensões).
    /// </summary>
    [Fact]
    public void Fissura_girante_no_teste_de_Willam()
    {
        const double e = 30e6, ft = 3e3, gf = 0.1, h = 0.1;
        double et = ft / e, delta = 2 * gf / (ft * h);
        double Soft(double x) => x <= et ? e * x : Math.Max(ft * (1 - x / delta) / (1 - et / delta), 0);
        var rotating = SolidPlasticMaterial.RotatingSmearedCrack(30e3, ft, gf) with { CharacteristicLength = h };
        var fixedCrack = SolidPlasticMaterial.SmearedCrack(30e3, ft, gf, 0.2) with { CharacteristicLength = h };
        double maxRotating = 0, maxFixed = 0;
        var checkedPoints = 0;
        foreach (var law in new[] { rotating, fixedCrack })
        {
            var committed = new double[law.StateSize];
            var history = new double[3];
            for (var k = 1; k <= 200; k++)
            {
                // Fase 1 até εx = 1,2·εt (fissurado); fase 2 com os incrementos de Willam; εz e os γ fora do plano nulos.
                double ex, ey, gxy;
                if (k <= 20)
                {
                    (ex, ey, gxy) = (1.2 * et * k / 20, 0, 0);
                }
                else
                {
                    var t = (k - 20) * 1.5 * delta / 180;
                    (ex, ey, gxy) = (1.2 * et + 0.5 * t, 0.75 * t, t);
                }

                var state = new double[law.StateSize];
                var (stress, _) = SolidMatrices.ConstitutiveUpdate(new[] { ex, ey, 0, gxy, 0, 0 }, committed, state, law, e, 0);
                committed = state;
                double sx = stress[0], sy = stress[1], txy = stress[3];
                var s1 = (sx + sy) / 2 + Math.Sqrt(Math.Pow((sx - sy) / 2, 2) + txy * txy);
                if (law.RotatingCrack)
                {
                    maxRotating = Math.Max(maxRotating, s1);
                    // Deformações principais no plano (ν = 0: equivalentes = deformações) e a lei uniaxial com a
                    // história de cada uma; as tensões principais são essas, em qualquer ordem.
                    var c = (ex + ey) / 2;
                    var r = Math.Sqrt(Math.Pow((ex - ey) / 2, 2) + gxy * gxy / 4);
                    double Law(double strain, ref double max)
                    {
                        var value = strain >= max ? Soft(strain) : max > et ? (strain > 0 ? Soft(max) / max * strain : e * strain) : e * strain;
                        max = Math.Max(max, strain);
                        return value;
                    }

                    var sa = Law(c + r, ref history[0]);
                    var sb = Law(c - r, ref history[1]);
                    var s2 = (sx + sy) / 2 - Math.Sqrt(Math.Pow((sx - sy) / 2, 2) + txy * txy);
                    Near(Math.Max(sa, sb), s1, absolute: 1e-6 * ft);
                    Near(Math.Min(sa, sb), s2, absolute: 1e-6 * ft);
                    // Coaxialidade: as direções principais da tensão são as da deformação.
                    if (r > 1e-12 && Math.Abs(sa - sb) > 1e-6 * ft)
                    {
                        var strainAngle = Math.Atan2(gxy, ex - ey);
                        var stressAngle = Math.Atan2(2 * txy, sx - sy) + (sa < sb ? Math.PI : 0);
                        Near(0, Math.Sin((strainAngle - stressAngle) / 2), absolute: 1e-6);
                    }

                    checkedPoints++;
                }
                else
                {
                    maxFixed = Math.Max(maxFixed, s1);
                }
            }
        }

        _out.WriteLine($"maior tensão principal: girante {maxRotating:F1} kPa, fixa (β = 0,2) {maxFixed:F1} kPa, ft = {ft}");
        Assert.True(maxRotating <= ft * (1 + 1e-9));
        Assert.True(maxFixed > 1.05 * ft, "A fissura fixa deveria travar tensões acima de ft.");
        Assert.True(checkedPoints == 200);
    }

    /// <summary>
    /// Esmagamento regularizado na fissura girante: prisma de concreto (ν = 0) comprimido com controle de
    /// deslocamento e a primeira camada de elementos 20% mais fraca (entalhe). A camada fraca sobe pela parábola até fc' em
    /// ε_c0' = 2·fc'/E e amolece; o resto descarrega pela secante do ponto em que parou (parábola do concreto mais
    /// forte em σ = fc'). Com a queda na deformação total σ = fc'·(Δc − ε)/(Δc − ε_c0'), Δc = 2·Gc/(fc'·h):
    /// u = (L − h)·ε_s(σ) + h·ε_c0'·σ/fc' + (2·Gc/fc')·(1 − σ/fc') (faixa de esmagamento, como a de fissuração de
    /// Bažant e Oh, 1983; Feenstra, 1993). Malhas de cubos de 0,1 e 0,05 m conferem com a fórmula, e a diferença
    /// entre elas fica no termo h·(ε_c0' − ε_s) do trecho elástico da faixa.
    /// Com entalhe raso (5%) o resto da peça está perto do topo da parábola quando a faixa passa do pico, a tangente de
    /// carga dele é quase nula e o Newton não escolhe a descarga; o passo cai na iteração com a rigidez inicial.
    /// </summary>
    [Theory]
    [InlineData(0.1, 0.8)]
    [InlineData(0.05, 0.8)]
    [InlineData(0.1, 0.95)]
    public void Esmagamento_regularizado_na_fissura_girante(double size, double notch)
    {
        const double e = 30e6, fc = 30e3, ft = 3e3, gf = 0.1, gc = 15, length = 0.4, side = 0.1;
        var model = new StructuralModel();
        SolidMesher.Box(model, V(0, 0, 0), V(length, side, side), (int)Math.Round(length / size), (int)Math.Round(side / size), (int)Math.Round(side / size),
            Iso(e, 0), SolidMeshType.Hexahedra);
        foreach (var n in model.Nodes.Where(n => n.X < 1e-9))
        {
            model.AddSupport(Fix(n, true, n.Y < 1e-9, n.Z < 1e-9));
        }

        var face = model.Nodes.Where(n => Math.Abs(n.X - length) < 1e-9).ToArray();
        var lc = new LoadCase("P");
        foreach (var n in face)
        {
            var wy = n.Y < 1e-9 || n.Y > side - 1e-9 ? 0.5 : 1;
            var wz = n.Z < 1e-9 || n.Z > side - 1e-9 ? 0.5 : 1;
            lc.Add(new NodalLoad(n, Fx: -wy * wz * size * size));
        }

        var weak = notch * fc;
        var materials = model.Solids.ToDictionary(so => so, so =>
            SolidPlasticMaterial.RotatingSmearedCrack(so.Nodes.Max(n => n.X) <= size + 1e-9 ? weak : fc, ft, gf, gc));
        var corner = face.First(n => n.Y < 1e-9 && n.Z < 1e-9);
        var steps = SolidPlasticityAnalysis.Run(model, lc, materials, steps: 100, control: (corner, 0, -1.15e-3));

        // Parte forte: ponto da parábola de fc com σ = fc' e descarga pela secante dele.
        double peakWeak = 2 * weak / e, peakStrong = 2 * fc / e;
        var strongStrain = peakStrong * (1 - Math.Sqrt(1 - weak / fc));
        double Shortening(double sigma) =>
            (length - size) * strongStrain * sigma / weak + size * peakWeak * sigma / weak + 2 * gc / weak * (1 - sigma / weak);
        var peak = steps.Max(st => st.LoadFactor);
        _out.WriteLine($"cubos de {size} m: pico {peak:F1} kPa (fc da camada fraca {weak:F0})");
        Assert.True(peak <= weak * (1 + 1e-6) && peak > 0.99 * weak);
        Assert.True(steps[^1].LoadFactor < 0.2 * weak, "O prisma deveria estar quase esmagado.");
        var checkedPoints = 0;
        var top = steps.ToList().FindIndex(st => st.LoadFactor == peak);
        foreach (var st in steps.Skip(top + 1))
        {
            if (st.LoadFactor > 0.95 * weak || st.LoadFactor < 0.05 * weak)
            {
                continue;
            }

            var u = -st.Displacements[corner.Id].Ux;
            _out.WriteLine($"  u = {u:E4}: σ = {st.LoadFactor:F1} (fechada {Shortening(st.LoadFactor):E4})");
            Near(Shortening(st.LoadFactor), u, relative: 2e-3);
            checkedPoints++;
        }

        Assert.True(checkedPoints >= 10, "O ramo descendente precisa ter pontos.");
    }
    /// <summary>
    /// Extrusão em tetraedros: pilar vazado (hexágono de raio 0,5 m com furo quadrado de 0,3 m, altura 2 m). Volume
    /// igual a área × altura; faces internas compartilhadas por exatamente dois tetraedros e as de fora somando a área
    /// do contorno (2A + perímetro × altura), o que mostra que as divisões dos prismas vizinhos conferem. Teste da
    /// malha (patch test) com compressão uniforme p no topo e expansão lateral livre: estado uniaxial exato,
    /// σz = −p e encurtamento p·H/E (lei de Hooke; Timoshenko e Goodier, Teoria da Elasticidade, 3ª ed., cap. 1),
    /// que os dois tetraedros reproduzem em todos os elementos.
    /// </summary>
    [Theory]
    [InlineData(SolidMeshType.LinearTetrahedra)]
    [InlineData(SolidMeshType.QuadraticTetrahedra)]
    public void Extrusao_em_tetraedros_confere_volume_faces_e_compressao_uniforme(SolidMeshType type)
    {
        const double e = 30e6, nu = 0.2, radius = 0.5, hole = 0.3, height = 2, p = 1000;
        var model = new StructuralModel();
        var outline = Enumerable.Range(0, 6).Select(i => V(radius * Math.Cos(i * Math.PI / 3), radius * Math.Sin(i * Math.PI / 3), 0)).ToArray();
        var opening = new[] { V(-hole / 2, -hole / 2, 0), V(-hole / 2, hole / 2, 0), V(hole / 2, hole / 2, 0), V(hole / 2, -hole / 2, 0) };
        var mesh = SolidMesher.Extrusion(model, outline, V(0, 0, height), 4, 0.15, Iso(e, nu), type, new[] { opening });

        var area = 3 * Math.Sqrt(3) / 2 * radius * radius - hole * hole;
        Assert.All(mesh.Solids, so => Assert.True(so.Volume > 0));
        Near(area * height, mesh.Solids.Sum(so => so.Volume), relative: 1e-12);

        Vector3 P(Node n) => V(n.X, n.Y, n.Z);
        var faces = mesh.Solids.SelectMany(so => so.Faces.Select(f => f.Take(3).Select(i => so.Nodes[i]).ToArray()))
            .GroupBy(f => string.Join(",", f.Select(n => n.Id).OrderBy(id => id)))
            .ToList();
        Assert.All(faces, g => Assert.InRange(g.Count(), 1, 2));
        var outside = faces.Where(g => g.Count() == 1)
            .Sum(g => { var f = g.First(); return Vector3.Cross(P(f[1]) - P(f[0]), P(f[2]) - P(f[0])).Length / 2; });
        Near(2 * area + (6 * radius + 4 * hole) * height, outside, relative: 1e-12);

        var bottom = model.Nodes.Where(n => Math.Abs(n.Z) < 1e-9).ToList();
        var first = bottom.OrderBy(n => n.X).ThenBy(n => n.Y).First();
        var last = bottom.OrderByDescending(n => n.X).First();
        foreach (var n in bottom)
        {
            model.AddSupport(Fix(n, n == first, n == first || n == last, true));
        }

        var lc = new LoadCase("p");
        foreach (var so in mesh.Solids)
        {
            for (var f = 0; f < so.Faces.Count; f++)
            {
                if (so.Faces[f].Take(3).All(i => Math.Abs(so.Nodes[i].Z - height) < 1e-9))
                {
                    lc.Add(new SolidFaceLoad(so, f, V(0, 0, -p)));
                }
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Near(p * area, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
        Assert.All(mesh.Layers[^1], n => Near(-p * height / e, r.Displacement(n.Id).Uz, relative: 1e-8));
        Assert.All(mesh.Solids, so => Near(-p, r.Solid(so.Id).Sz, relative: 1e-8));
        _out.WriteLine($"{type}: {mesh.Solids.Count} tetraedros, {model.Nodes.Count} nós");
    }

    /// <summary>
    /// Amolecimento da compressão pela tração transversal na fissura girante (ν = 0, ponto único): com ε1 de tração
    /// no eixo x, o pico em z cai para fc·β, β = 1/(0,8 + 0,34·ε1/ε_c0) (Vecchio e Collins, "The Modified Compression
    /// Field Theory", ACI Journal, 1986, eq. 11), na deformação 2·fc·β/E da parábola. Sem tração, β = 1 (não sobe).
    /// Confinamento: com compressão lateral σl nos eixos x e y, o pico em z sobe para fcc = fc + 4,1·σl (Richart,
    /// Brandtzaeg e Brown, 1928), em 2·fcc/E; σl é a tensão da parábola lateral. Desligados, o pico fica em fc.
    /// </summary>
    [Fact]
    public void Fissura_girante_com_amolecimento_por_tracao_e_confinamento()
    {
        const double e = 30e6, fc = 30e3, ft = 3e3;
        var basic = SolidPlasticMaterial.RotatingSmearedCrack(fc, ft, 0.1, 15) with { CharacteristicLength = 0.1 };
        double Sz(SolidPlasticMaterial law, double ex, double ey, double ez) =>
            SolidMatrices.ConstitutiveUpdate(new[] { ex, ey, ez, 0, 0, 0 }, new double[16], new double[16], law, e, 0).Stress[2];
        double Peak(SolidPlasticMaterial law, double ex, double ey, double f)
        {
            var strain = 2 * f / e;
            Assert.True(Sz(law, ex, ey, -0.99 * strain) > Sz(law, ex, ey, -strain));
            Assert.True(Sz(law, ex, ey, -1.01 * strain) > Sz(law, ex, ey, -strain));
            return -Sz(law, ex, ey, -strain);
        }

        var softening = basic with { CompressionSoftening = true };
        const double tension = 0.002, peakStrain = 2 * fc / e;
        var beta = 1 / (0.8 + 0.34 * tension / peakStrain);
        Near(fc * beta, Peak(softening, tension, 0, fc * beta), relative: 1e-12);
        Near(fc, Peak(softening, 0, 0, fc), relative: 1e-12);
        Near(fc, Peak(basic, tension, 0, fc), relative: 1e-12);

        var confined = basic with { Confinement = true };
        var lateral = 0.05 * peakStrain;
        var r = lateral / peakStrain;
        var fcc = fc + 4.1 * fc * (2 * r - r * r);
        Near(fcc, Peak(confined, -lateral, -lateral, fcc), relative: 1e-12);
        Near(fc, Peak(basic, -lateral, -lateral, fc), relative: 1e-12);
        _out.WriteLine($"β = {beta:F4} (pico {fc * beta:F0}); fcc = {fcc:F0} com σl = {fc * (2 * r - r * r):F0}");

        Assert.Throws<ArgumentException>(() => (SolidPlasticMaterial.RotatingSmearedCrack(fc, ft, 0.1) with { Confinement = true }).Check());
    }
}
