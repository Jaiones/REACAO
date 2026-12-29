using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Tipos de laje no modelo de análise (ADR 0132, item 3; formato 19).</summary>
public class SlabTypeAnalysisTests
{
    private const double A = 8, Ev = 30e6, Nu = 0.3, Q = 10;
    private static readonly Material Concrete = new("concreto", Ev, 0, Ev / (2 * (1 + Nu)));

    private static readonly Vector3[] Square = { new(0, 0, 0), new(A, 0, 0), new(A, A, 0), new(0, A, 0) };

    private static void SimplySupport(StructuralModel analysis)
    {
        foreach (var n in analysis.Nodes.Where(n => n.X < 1e-9 || n.Y < 1e-9 || n.X > A - 1e-9 || n.Y > A - 1e-9))
        {
            var origin = n.X < 1e-9 && n.Y < 1e-9;
            bool alongX = n.Y < 1e-9 || n.Y > A - 1e-9, alongY = n.X < 1e-9 || n.X > A - 1e-9;
            analysis.AddSupport(new Support(n, new[] { origin, origin || (n.X > A - 1e-9 && n.Y < 1e-9), true, alongY, alongX, origin }));
        }
    }

    /// <summary>
    /// Nervurada bidirecional (entre-eixo 0,60, nervura 0,10, altura 0,30, mesa 0,05 m). Seção T de uma nervura, à mão:
    /// centro de gravidade a 0,09318 m do topo, I = 4,4328·10⁻⁴ m⁴, h_eq = ∛(12·I/0,60) = 0,20697 m. Concreto por área:
    /// 0,05 + 0,25·(2·0,10·0,60 − 0,10²)/0,60² = 0,12639 m. Torção: a nervurada só tem a da mesa e a das almas,
    /// D_xy = G·(h_f³/12 + J/(2s)), J da alma de 0,25 × 0,10 = 0,25·0,10³·(1/3 − 0,21·0,4·(1 − 0,4⁴/12)) = 6,2381·10⁻⁵ m⁴
    /// (Young e Budynas, Roark, 7ª ed., tabela 10.7, caso 4), e o fator sobre a casca é (h_f³ + 6J/s)/h_eq³ = 0,08446.
    /// Simplesmente apoiada em quadrado de 8 m, a flecha no centro confere em 1% com a série de Navier da placa
    /// ortotrópica sem o termo cruzado de Poisson, D_x = D_y = E·h_eq³/12 e H = f·E·h_eq³/(12·(1 + ν)) (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells,
    /// 2ª ed., art. 87, eq. 213 e art. 86); com f = 1 a série volta a 0,00406·q·a⁴/D da maciça (art. 30, tabela 8).
    /// </summary>
    [Fact]
    public void Nervurada_bidirecional_vira_casca_com_espessura_equivalente()
    {
        var model = new StructuralModel();
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.60, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        model.SetPlate(new Plate(1, Square, 0.30, Concrete, 0.5) { System = system });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));

        var analysis = AnalysisModel.Build(model).Model;
        Assert.All(analysis.Shells, s =>
        {
            Near(0.126389, s.Thickness, relative: 1e-5);
            Near(0.206967, s.BendingThickness!.Value, relative: 1e-5);
            Near(0.084460, s.Modifiers!.Twist, relative: 1e-4);
        });

        SimplySupport(analysis);
        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        var centre = analysis.Nodes.Single(n => Math.Abs(n.X - A / 2) < 1e-9 && Math.Abs(n.Y - A / 2) < 1e-9);
        var h = 0.206967;
        var d = Ev * h * h * h / (12 * (1 - Nu * Nu));
        Near(0.00406 * Q * Math.Pow(A, 4) / d, Navier(d, d), relative: 0.005);
        Near(Navier((1 - Nu * Nu) * d, 0.084460 * (1 - Nu) * d), -r.Displacement(centre.Id).Uz, relative: 0.01);
    }

    /// <summary>
    /// Nervurada do prédio de Paiva (UFRJ, 2023: entre-eixo 0,61, nervura 0,096, altura 0,26, mesa 0,05 m) em 12 × 14
    /// entre-eixos, simplesmente apoiada, 6,68 kN/m², contra a grelha das nervuras: barras T a cada 0,61 m com a inércia da
    /// seção T e a torção da alma mais meia faixa de mesa, J = J_alma + s·h_f³/6. A grelha dá 20,18 kN·m por nervura no
    /// centro (33,09 kN·m/m) e 16,39 mm, iguais na OpenSees 3.8 (elasticBeamColumn). A casca equivalente com a torção da
    /// nervurada fica a 5% dos momentos e da flecha da grelha; com a torção de placa maciça (como era) ficava uns 38% abaixo, e com o
    /// Poisson da maciça a flecha ficava uns 15% abaixo.
    /// </summary>
    [Fact]
    public void Casca_da_nervurada_bidirecional_bate_com_a_grelha_das_nervuras()
    {
        const double s = 0.61, bw = 0.096, h = 0.26, hf = 0.05, q = 6.68, e = 24150e3;
        const int nx = 12, ny = 14;
        double lx = nx * s, ly = ny * s;
        var c = new Material("C25", e, 0, e / 2.4);
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = s, RibWidth = bw, TotalHeight = h, Topping = hf };
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, [new(0, 0, 0), new(lx, 0, 0), new(lx, ly, 0), new(0, ly, 0)], h, c, s / 2) { System = system });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -q, ShellLoadDirection.GlobalZ));
        var shell = AnalysisModel.Build(model).Model;
        bool Edge(Node n) => n.X < 1e-9 || n.Y < 1e-9 || n.X > lx - 1e-9 || n.Y > ly - 1e-9;
        foreach (var n in shell.Nodes.Where(Edge))
            shell.AddSupport(new Support(n, [n.X < 1e-9 && n.Y < 1e-9, n.Y < 1e-9 && (n.X < 1e-9 || n.X > lx - 1e-9), true, false, false, false]));
        var plate = LinearStaticAnalysis.Run(shell, shell.LoadCases[0]);
        var centre = shell.Nodes.Single(n => Math.Abs(n.X - lx / 2) < 1e-9 && Math.Abs(n.Y - ly / 2) < 1e-9);
        var mx = plate.ShellAverageAtNode(centre.Id).Mx;

        // Grelha das nervuras.
        var (aFlange, aWeb, web) = (s * hf, bw * (h - hf), h - hf);
        var y = (aFlange * hf / 2 + aWeb * (hf + web / 2)) / (aFlange + aWeb);
        var inertia = s * hf * hf * hf / 12 + aFlange * (y - hf / 2) * (y - hf / 2) + bw * web * web * web / 12 + aWeb * Math.Pow(hf + web / 2 - y, 2);
        var jWeb = web * bw * bw * bw * (1.0 / 3 - 0.21 * bw / web * (1 - Math.Pow(bw / web, 4) / 12));
        var tee = new Section("T", aFlange + aWeb, inertia, inertia, jWeb + s * hf * hf * hf / 6);
        var grid = new StructuralModel();
        int Id(int i, int j) => 1 + i + (nx + 1) * j;
        for (var j = 0; j <= ny; j++)
            for (var i = 0; i <= nx; i++)
                grid.AddNode(Id(i, j), i * s, j * s, 0);
        var member = 1;
        var (central, cross) = (0, 0);
        for (var j = 0; j <= ny; j++)
            for (var i = 0; i <= nx; i++)
            {
                if (i < nx)
                {
                    if (i == nx / 2 && j == ny / 2)
                        central = member;
                    grid.AddMember(new Member(member++, grid.GetNode(Id(i, j)), grid.GetNode(Id(i + 1, j)), tee, c));
                }

                if (j < ny)
                {
                    if (i == nx / 2 && j == ny / 2)
                        cross = member;
                    grid.AddMember(new Member(member++, grid.GetNode(Id(i, j)), grid.GetNode(Id(i, j + 1)), tee, c));
                }
            }

        foreach (var n in grid.Nodes.Where(Edge))
            grid.AddSupport(new Support(n, [n.X < 1e-9 && n.Y < 1e-9, n.Y < 1e-9 && (n.X < 1e-9 || n.X > lx - 1e-9), true, false, false, false]));
        var load = grid.AddLoadCase(new LoadCase("q"));
        foreach (var n in grid.Nodes)
            load.Add(new NodalLoad(n, Fz: -q * s * s));
        var ribs = LinearStaticAnalysis.Run(grid, load);
        var rib = Math.Abs(ribs.InternalForcesAt(central, 0).My);
        Near(20.18, rib, relative: 0.002);
        Near(16.385e-3, -ribs.Displacement(Id(nx / 2, ny / 2)).Uz, relative: 0.002);
        Near(rib / s, Math.Abs(mx), relative: 0.05);
        Near(Math.Abs(ribs.InternalForcesAt(cross, 0).My) / s, Math.Abs(plate.ShellAverageAtNode(centre.Id).My), relative: 0.05);
        Near(-ribs.Displacement(Id(nx / 2, ny / 2)).Uz, -plate.Displacement(centre.Id).Uz, relative: 0.05);
    }

    /// <summary>Flecha no centro da placa ortotrópica quadrada (lado <see cref="A"/>) simplesmente apoiada, carga q, série de Navier (D_x = D_y = d).</summary>
    private static double Navier(double d, double hRigidity)
    {
        var w = 0.0;
        for (var m = 1; m < 200; m += 2)
            for (var n = 1; n < 200; n += 2)
                w += 16 * Q / (Math.Pow(Math.PI, 6) * m * n) * Math.Sin(m * Math.PI / 2) * Math.Sin(n * Math.PI / 2)
                    / ((d * Math.Pow(m, 4) + 2 * hRigidity * m * m * n * n + d * Math.Pow(n, 4)) / Math.Pow(A, 4));
        return w;
    }

    /// <summary>
    /// Região maciça de 0,30 m numa nervurada bidirecional (2 × 2 m no canto de 8 × 8 m, malha de 0,5 m): os 16 elementos
    /// dela ficam maciços, sem espessura de flexão própria e com a torção de placa (sem o fator da nervurada), e
    /// saem no mapa das cascas maciças da placa; os demais seguem com a casca equivalente (geometria, sem fonte).
    /// </summary>
    [Fact]
    public void Regiao_macica_da_nervurada_fica_macica_e_sai_no_mapa()
    {
        var model = new StructuralModel();
        var system = new SlabSystem(SlabType.Ribbed) { TwoWay = true, RibSpacing = 0.60, RibWidth = 0.10, TotalHeight = 0.30, Topping = 0.05 };
        var corner = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 2, 0), new Vector3(0, 2, 0) };
        model.SetPlate(new Plate(1, Square, 0.30, Concrete, 0.5) { System = system, Regions = [new SlabRegion(SlabRegionKind.Solid, corner) { Thickness = 0.30 }] });

        var built = AnalysisModel.Build(model);
        var solid = built.Model.Shells.Where(s => s.Thickness == 0.30).ToList();
        Assert.Equal(16, solid.Count);
        Assert.All(solid, s => { Assert.Null(s.BendingThickness); Assert.Null(s.Modifiers); });
        Assert.Equal(solid.Select(s => s.Id).Order(), built.PlateSolidShells[1].Order());
        Assert.All(built.Model.Shells.Except(solid), s => Assert.True(s.Modifiers!.Twist < 1));
    }

    /// <summary>
    /// Capitel de 2 × 2 m no meio de uma maciça de 0,12 m de 8 × 8 m, com malha de 0,5 m (região maciça de 4 × 4 m): os 16 elementos dentro dele ficam com
    /// 0,25 m, os demais com 0,12 m; o capitel ganha de uma região maciça que o cobre.
    /// </summary>
    [Fact]
    public void Capitel_e_regiao_macica_mudam_a_espessura_dos_elementos()
    {
        Vector3[] Box(double x0, double x1) => new[] { new Vector3(x0, x0, 0), new Vector3(x1, x0, 0), new Vector3(x1, x1, 0), new Vector3(x0, x1, 0) };
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5)
        {
            Regions = new[]
            {
                new SlabRegion(SlabRegionKind.Solid, Box(2, 6)) { Thickness = 0.18 },
                new SlabRegion(SlabRegionKind.Drop, Box(3, 5)) { Thickness = 0.25 },
            },
        });

        var built = AnalysisModel.Build(model);
        var shells = built.Model.Shells;
        Assert.Equal(256, shells.Count);
        Assert.Equal(16, shells.Count(s => s.Thickness == 0.25));
        Assert.Equal(64 - 16, shells.Count(s => s.Thickness == 0.18));
        Assert.Equal(256 - 64, shells.Count(s => s.Thickness == 0.12));
        Assert.All(shells, s => Assert.Null(s.BendingThickness));
        Assert.Contains(built.Notes, n => n.Contains("64 elementos"));
    }

    /// <summary>
    /// Região maciça de 3,1 × 3,1 m fora da grade de 0,5 m: a malha passa pelos cantos dela e os elementos com a
    /// espessura da região somam exatamente a área dela (geometria, sem fonte).
    /// </summary>
    [Fact]
    public void Malha_segue_o_contorno_da_regiao()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5)
        {
            Regions = new[] { new SlabRegion(SlabRegionKind.Solid, new[] { new Vector3(2.2, 2.2, 0), new Vector3(5.3, 2.2, 0), new Vector3(5.3, 5.3, 0), new Vector3(2.2, 5.3, 0) }) { Thickness = 0.18 } },
        });

        var shells = AnalysisModel.Build(model).Model.Shells;
        static double Area(ShellElement s)
        {
            var p = s.Nodes;
            var a = 0.0;
            for (var i = 0; i < p.Count; i++)
                a += p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y;
            return Math.Abs(a) / 2;
        }

        Assert.Equal(3.1 * 3.1, shells.Where(s => s.Thickness == 0.18).Sum(Area), 9);
        Assert.Equal(64, shells.Sum(Area), 9);
    }

    /// <summary>
    /// Rebaixo de 2 × 2 m e 0,10 m no meio de uma maciça de 0,12 m de 8 × 8 m, simplesmente apoiada, malha de 0,5 m: os
    /// 16 elementos descem 0,10 m, os 16 nós do contorno do rebaixo ficam ligados ao plano por corpo rígido e os 9
    /// internos só existem embaixo. As reações somam a carga (equilíbrio). Com degrau quase nulo a flecha no centro volta à
    /// da laje plana, w = 0,00406·q·a⁴/D (Timoshenko e Woinowsky-Krieger, 2ª ed., art. 30, tabela 8), em 1%; com o
    /// degrau de 0,10 m a laje fica mais rígida (binário de membrana no degrau), entre 70% e 95% da plana.
    /// </summary>
    [Fact]
    public void Rebaixo_desloca_o_plano_e_liga_o_degrau()
    {
        var model = new StructuralModel();
        var box = new[] { new Vector3(3, 3, 0), new Vector3(5, 3, 0), new Vector3(5, 5, 0), new Vector3(3, 5, 0) };
        model.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5) { Regions = new[] { new SlabRegion(SlabRegionKind.Recess, box) { Offset = -0.10 } } });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));

        var built = AnalysisModel.Build(model);
        var analysis = built.Model;
        Assert.Equal(16, analysis.Shells.Count(sh => sh.Nodes.All(n => Math.Abs(n.Z + 0.10) < 1e-12)));
        Assert.Equal(16, analysis.RigidBodies.Count);
        Assert.Equal(16 + 9, analysis.Nodes.Count(n => Math.Abs(n.Z + 0.10) < 1e-12));
        Assert.Contains(built.Notes, n => n.Contains("rebaixo") && n.Contains("corpo rígido"));

        SimplySupport(analysis);
        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        Near(Q * A * A, analysis.Supports.Sum(sp => r.Reaction(sp.Node.Id).Fz), relative: 1e-9);
        double Centre(StructuralModel m, AnalysisResult res) => -res.Displacement(m.Nodes.Single(n => Math.Abs(n.X - A / 2) < 1e-9 && Math.Abs(n.Y - A / 2) < 1e-9).Id).Uz;
        var flat = 0.00406 * Q * Math.Pow(A, 4) / (Ev * 0.12 * 0.12 * 0.12 / (12 * (1 - Nu * Nu)));

        // Degrau quase nulo: volta à laje plana (os elos não mudam a flexão).
        var thin = new StructuralModel();
        thin.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5) { Regions = new[] { new SlabRegion(SlabRegionKind.Recess, box) { Offset = -0.0001 } } });
        thin.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));
        var thinModel = AnalysisModel.Build(thin).Model;
        SimplySupport(thinModel);
        Near(flat, Centre(thinModel, LinearStaticAnalysis.Run(thinModel, thinModel.LoadCases[0])), relative: 0.01);

        // Degrau de 0,10 m: o anel em volta e o miolo rebaixado trabalham como binário de membrana, e a laje enrijece.
        var w = Centre(analysis, r);
        Assert.InRange(w, 0.7 * flat, 0.95 * flat);
    }

    /// <summary>
    /// Fator de rigidez da placa (formato 33, NBR 6118 15.7.3): D = f·E·t³/12(1−ν²), então a flecha da laje apoiada é a
    /// de Timoshenko e Woinowsky-Krieger (2ª ed., art. 30, tabela 8) dividida por f, também numa região maciça.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Fator_de_rigidez_divide_a_flecha(bool region)
    {
        double Deflection(double factor)
        {
            var model = new StructuralModel();
            model.SetPlate(new Plate(1, Square, region ? 0.10 : 0.12, Concrete, 0.5)
            {
                StiffnessFactor = factor,
                Regions = region ? new[] { new SlabRegion(SlabRegionKind.Solid, Square) { Thickness = 0.12 } } : null,
            });
            model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));
            var analysis = AnalysisModel.Build(model).Model;
            SimplySupport(analysis);
            var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
            return -r.Displacement(analysis.Nodes.Single(n => Math.Abs(n.X - A / 2) < 1e-9 && Math.Abs(n.Y - A / 2) < 1e-9).Id).Uz;
        }

        var flat = 0.00406 * Q * Math.Pow(A, 4) / (Ev * 0.12 * 0.12 * 0.12 / (12 * (1 - Nu * Nu)));
        Near(flat, Deflection(1), relative: 0.01);
        Near(flat / 0.4, Deflection(0.4), relative: 0.01);
    }

    /// <summary>Tipo ainda sem modelo próprio (vigota) e rebaixo: calcula como maciça e avisa nas notas.</summary>
    [Fact]
    public void Tipo_unidirecional_e_rebaixo_ainda_avisam()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square, 0.12, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.PrecastJoist) { Direction = new Vector3(1, 0, 0), Topping = 0.04, Product = "VT 12" },
            Regions = new[] { new SlabRegion(SlabRegionKind.Recess, Square) { Offset = -0.05 } },
        });

        var built = AnalysisModel.Build(model);
        Assert.All(built.Model.Shells, s => Assert.Equal(0.12, s.Thickness));
        Assert.Contains(built.Notes, n => n.Contains("PrecastJoist") && n.Contains("maciça") && n.Contains("entre-eixo"));
        Assert.Contains(built.Notes, n => n.Contains("rebaixo") && n.Contains("deslocados"));
    }
}

/// <summary>Lajes unidirecionais como grelha de nervuras T mais a capa em casca (ADR 0132, item 3, parte 2).</summary>
public class OneWaySlabGridTests
{
    private const double L = 4, B = 6, Ev = 30e6, Nu = 0.2, Q = 5;
    private const double S = 0.6, Bw = 0.1, H = 0.30, Hf = 0.05;
    private static readonly Material Concrete = new("concreto", Ev, 0, Ev / (2 * (1 + Nu)));
    private static readonly Vector3[] Rectangle = { new(0, 0, 0), new(L, 0, 0), new(L, B, 0), new(0, B, 0) };

    private static SlabSystem Ribbed(Vector3? direction = null) =>
        new(SlabType.Ribbed) { Direction = direction ?? new Vector3(1, 0, 0), RibSpacing = S, RibWidth = Bw, TotalHeight = H, Topping = Hf };

    /// <summary>
    /// Nervurada 1D de 4 × 6 m com nervuras em X, apoiada só nos lados x = 0 e x = 4: dez nervuras (y = 0,3 a 5,7),
    /// concreto da grelha mais a capa igual a A·hf + 10·L·bw·(h − hf), soma das reações igual a q·A e flecha no meio
    /// como a da viga biapoiada de seção T com a faixa de um entre-eixo, w = 5·q·s·L⁴/(384·E·I_T), I_T = 4,4328·10⁻⁴ m⁴
    /// (seção do teste da nervurada bidirecional), em 2% (a capa ainda flete na transversal).
    /// </summary>
    [Fact]
    public void Nervurada_unidirecional_vira_grelha_e_flete_como_viga_T()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Rectangle, 0.30, Concrete, 0.25) { System = Ribbed() });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));

        var built = AnalysisModel.Build(model);
        var analysis = built.Model;
        Assert.Equal(10, built.PlateRibs[1].Count);
        Assert.All(analysis.Shells, s => Assert.Equal(Hf, s.Thickness));
        double ShellArea(ShellElement s)
        {
            var p = s.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToArray();
            return Vector3.Cross(p[2] - p[0], p[3] - p[1]).Length / 2;
        }

        var volume = analysis.Shells.Sum(s => ShellArea(s) * s.Thickness) + analysis.Members.Sum(m => m.Length * m.Section.Area);
        Near(L * B * Hf + 10 * L * Bw * (H - Hf), volume, relative: 1e-9);

        var supported = analysis.Nodes.Where(n => n.X < 1e-9 || n.X > L - 1e-9).ToList();
        foreach (var n in supported)
        {
            var corner = n.X < 1e-9 && n.Y < 1e-9;
            analysis.AddSupport(new Support(n, new[] { n.X < 1e-9, corner, true, false, false, corner }));
        }

        var r = LinearStaticAnalysis.Run(analysis, analysis.LoadCases[0]);
        Near(Q * L * B, supported.Sum(n => r.Reaction(n.Id).Fz), relative: 1e-9);
        var mid = analysis.Nodes.Single(n => Math.Abs(n.X - L / 2) < 1e-9 && Math.Abs(n.Y - 2.7) < 1e-9);
        var expected = 5 * Q * S * Math.Pow(L, 4) / (384 * Ev * 4.43276515e-4);
        Near(expected, -r.Displacement(mid.Id).Uz, relative: 0.02);
    }

    /// <summary>
    /// Fator de rigidez da laje (NBR 6118:2023, 15.7.3, 0,3·E·I nas lajes para a estabilidade global) na nervurada 1D:
    /// vale na capa e nas nervuras, e a flecha da viga T (só flexão) fica dividida por 0,3. Antes as nervuras ficavam
    /// inteiras, a laje ficava mais rígida que o pedido e a 2ª ordem saía menor (contra a segurança).
    /// </summary>
    [Fact]
    public void Fator_de_rigidez_vale_nas_nervuras()
    {
        double Mid(double factor)
        {
            var model = new StructuralModel();
            model.SetPlate(new Plate(1, Rectangle, 0.30, Concrete, 0.25) { System = Ribbed(), StiffnessFactor = factor });
            model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));
            var built = AnalysisModel.Build(model);
            var a = built.Model;
            Assert.DoesNotContain(built.Notes, n => n.Contains("rigidez inteira"));
            Assert.All(built.PlateRibs[1], id => Assert.Equal(factor, a.GetMember(id).Modifiers?.BendingY ?? 1));
            foreach (var n in a.Nodes.Where(n => n.X < 1e-9 || n.X > L - 1e-9))
            {
                var corner = n.X < 1e-9 && n.Y < 1e-9;
                a.AddSupport(new Support(n, new[] { n.X < 1e-9, corner, true, false, false, corner }));
            }

            var r = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
            return -r.Displacement(a.Nodes.Single(n => Math.Abs(n.X - L / 2) < 1e-9 && Math.Abs(n.Y - 2.7) < 1e-9).Id).Uz;
        }

        // A cortante das nervuras não muda com o fator: a razão fica perto de 1/0,3, um pouco abaixo.
        Near(1 / 0.3, Mid(0.3) / Mid(1), relative: 0.03);
    }

    /// <summary>Abertura de 1 × 1 m: as nervuras que a cruzam param nela (duas por nervura cortada).</summary>
    [Fact]
    public void Nervuras_param_na_abertura()
    {
        var model = new StructuralModel();
        var hole = new[] { new Vector3(1.5, 2.5, 0), new Vector3(2.5, 2.5, 0), new Vector3(2.5, 3.5, 0), new Vector3(1.5, 3.5, 0) };
        model.SetPlate(new Plate(1, Rectangle, 0.30, Concrete, 0.25) { System = Ribbed(), Openings = new[] { hole } });

        var built = AnalysisModel.Build(model);
        // As nervuras em y = 2,7, 3,3 cruzam a abertura (y de 2,5 a 3,5): 8 inteiras + 2 × 2 trechos.
        Assert.Equal(12, built.PlateRibs[1].Count);
    }

    /// <summary>Treliçada 2D: nervuras nas duas direções; sem o entre-eixo, maciça com nota que diz o campo.</summary>
    [Fact]
    public void Trelicada_2D_e_falta_de_dado()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Rectangle, 0.20, Concrete, 0.25)
        {
            System = Ribbed() with { Type = SlabType.Lattice, TwoWay = true, Product = "TR 8644" },
        });
        model.SetPlate(new Plate(2, Rectangle.Select(p => p + new Vector3(10, 0, 0)).ToArray(), 0.20, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.PrecastJoist) { Direction = new Vector3(1, 0, 0), Topping = 0.04, Product = "VT" },
        });

        var built = AnalysisModel.Build(model);
        Assert.Equal(10 + 7, built.PlateRibs[1].Count); // 10 em X (y = 0,3…5,7) e 7 em Y (x = 0,3…3,9)
        Assert.False(built.PlateRibs.ContainsKey(2));
        Assert.Contains(built.Notes, n => n.StartsWith("Placa 2") && n.Contains("entre-eixo") && n.Contains("maciça"));
    }

    /// <summary>Direção oblíqua ao contorno: maciça, com nota.</summary>
    [Fact]
    public void Direcao_obliqua_fica_macica()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Rectangle, 0.30, Concrete, 0.5) { System = Ribbed(new Vector3(1, 1, 0)) });
        var built = AnalysisModel.Build(model);
        Assert.Empty(built.PlateRibs);
        Assert.All(built.Model.Shells, s => Assert.Equal(0.30, s.Thickness));
        Assert.Contains(built.Notes, n => n.Contains("paralelos ou perpendiculares"));
    }
}

/// <summary>Alveolar e steel deck como faixas biapoiadas (ADR 0132, item 3, parte 3; formato 21).</summary>
public class StripSlabTests
{
    private const double L = 6, Ev = 30e6, Gamma = 25, Q = 5, Im = 8e-4, Weight = 2.8, Topping = 0.05;
    private static readonly Material Concrete = new("concreto", Ev, Gamma, Ev / 2.4);

    private static (StructuralModel Model, AnalysisModel Built) Build(double width, ShellLoadDirection direction = ShellLoadDirection.GlobalZ, double? topping = null)
    {
        var model = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, width, 0), new Vector3(0, width, 0) };
        model.SetPlate(new Plate(1, outline, 0.2, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.HollowCore)
            {
                Direction = new Vector3(1, 0, 0), Product = "LP 20", InertiaPerMeter = Im, SelfWeight = Weight, Topping = topping,
            },
        });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, direction));
        model.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        var built = AnalysisModel.Build(model);
        foreach (var n in built.Model.Nodes.Where(n => n.X < 1e-9 || n.X > L - 1e-9).ToList())
            built.Model.AddSupport(new Support(n, new[] { n.X < 1e-9, true, true, true, false, false }));
        return (model, built);
    }

    /// <summary>
    /// Alveolar de 6 m de vão por 2,4 m, em faixas de 0,40 m: seis faixas biapoiadas, sem casca. A flecha no meio é a da
    /// viga biapoiada com a inércia por metro, w = 5·q·L⁴/(384·E·I) (Hibbeler, Resistência dos Materiais, 7ª ed.,
    /// apêndice C), mais a parcela de cortante q·L²/(8·G·A_s), com A_s = 5/6 da faixa retangular equivalente (Timoshenko
    /// e Gere, Mecânica dos Sólidos, vol. 1, seção 9.11); sem capa, o peso é o do catálogo e a soma das reações fecha com q·área.
    /// </summary>
    [Fact]
    public void Alveolar_vira_faixas_biapoiadas_com_inercia_e_peso_do_catalogo()
    {
        var (_, built) = Build(2.4);
        var a = built.Model;
        Assert.Equal(6, built.PlateRibs[1].Count);
        Assert.Empty(a.Shells);
        Assert.All(built.PlateRibs[1], id => Assert.Equal(0, a.GetMember(id).ConnectionAtStart.My));

        var q = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        Near(Q * L * 2.4, a.Nodes.Sum(n => q.Reaction(n.Id).Fz), relative: 1e-9);
        var strip = a.GetMember(built.PlateRibs[1][0]);
        var mid = q.DeflectionAt(strip.Id, L / 2);
        var ends = (q.Displacement(strip.Start.Id).Uz + q.Displacement(strip.End.Id).Uz) / 2;
        const double w = 0.4;
        var h = Math.Cbrt(12 * Im);
        var shear = Q * w * L * L / (8 * Concrete.ShearModulus * w * h * 5 / 6);
        Near(5 * Q * Math.Pow(L, 4) / (384 * Ev * Im) + shear, -(mid.Uz - ends), relative: 1e-6);

        var g = LinearStaticAnalysis.Run(a, a.LoadCases[1]);
        Near(Weight * L * 2.4, a.Nodes.Sum(n => g.Reaction(n.Id).Fz), relative: 1e-9);
    }

    /// <summary>
    /// Laje de 2,5 m de largura, que não é múltipla de 0,40 m: seis faixas de 2,5/6 m, e a soma das reações do peso próprio
    /// fecha com o peso do catálogo na área inteira (equilíbrio; antes as faixas somavam 2,4 m).
    /// </summary>
    [Fact]
    public void Faixas_somam_a_largura_inteira_da_laje()
    {
        var (_, built) = Build(2.5);
        Assert.Equal(6, built.PlateRibs[1].Count);
        var g = LinearStaticAnalysis.Run(built.Model, built.Model.LoadCases[1]);
        Near(Weight * L * 2.5, built.Model.Nodes.Sum(n => g.Reaction(n.Id).Fz), relative: 1e-9);
    }

    /// <summary>
    /// Com capa de 0,05 m, a capa vira casca só de membrana (1/1000 da flexão e da cortante) e as faixas levam a inércia
    /// inteira (ADR 00199): o peso soma catálogo e capa (2,8 + 25·0,05 kN/m²), e a carga num ponto de uma faixa fica nas
    /// pontas dela, como na laje biapoiada em uma direção. A largura efetiva da carga concentrada fica com o projetista.
    /// </summary>
    [Fact]
    public void Capa_em_casca_fica_so_com_a_membrana()
    {
        var (_, built) = Build(2.4, topping: Topping);
        var a = built.Model;
        Assert.NotEmpty(a.Shells);
        Assert.All(a.Shells, sh => Assert.Equal(Topping, sh.Thickness));
        Assert.All(a.Shells, sh => Assert.Equal(new ShellModifiers(Bending: 0.001, Shear: 0.001) { Topping = true }, sh.Modifiers));
        Assert.All(built.PlateRibs[1], id => Assert.Equal(Im * 0.4, a.GetMember(id).Section.InertiaY, 12));
        Assert.Contains(built.Notes, n => n.Contains("capa de 0,05 m em casca") || n.Contains("capa de 0.05 m em casca"));
        var g = LinearStaticAnalysis.Run(a, a.LoadCases[1]);
        Near((Weight + Gamma * Topping) * L * 2.4, a.Supports.Sum(sp => g.Reaction(sp.Node.Id).Fz), relative: 1e-9);

        // 10 kN no meio da faixa da borda (y = 0,2): quase tudo nas pontas dela.
        var point = a.Nodes.Single(n => Math.Abs(n.X - L / 2) < 1e-9 && Math.Abs(n.Y - 0.2) < 1e-9);
        var p = LinearStaticAnalysis.Run(a, new LoadCase("P").Add(new NodalLoad(point, Fz: -10)));
        var own = a.Supports.Where(sp => Math.Abs(sp.Node.Y - 0.2) < 1e-9).Sum(sp => p.Reaction(sp.Node.Id).Fz);
        Near(10, a.Supports.Sum(sp => p.Reaction(sp.Node.Id).Fz), relative: 1e-9);
        Assert.InRange(own, 9.5, 10.5);
    }

    /// <summary>
    /// Steel deck de 6 m × 2,4 m com capa de 0,05 m e 10 kN num nó a 1 m do apoio, sobre a faixa do meio (y = 1,0). A
    /// largura efetiva é a da EN 1994-1-1, 9.4.3 (fórmula 9.2, vão biapoiado): b_em = 2·h_c + 2·L_p·(1 − L_p/L) =
    /// 0,1 + 2·1·(5/6) = 1,7667 m, centrada no nó. Cada faixa leva P vezes a parte da largura dela dentro de b_em: as três
    /// do meio, 0,40/1,7667; as de y = 0,2 e 1,8, 0,2833/1,7667; a de y = 2,2, nada. Sem a largura, a carga fica no nó.
    /// </summary>
    [Fact]
    public void Carga_concentrada_no_steel_deck_vai_pela_largura_efetiva()
    {
        StructuralModel Deck()
        {
            var model = new StructuralModel();
            var outline = new[] { new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, 2.4, 0), new Vector3(0, 2.4, 0) };
            var node = model.AddNode(1, 1.0, 1.0, 0);
            model.SetPlate(new Plate(1, outline, 0.2, Concrete, 0.4)
            {
                System = new SlabSystem(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Product = "MF-75", InertiaPerMeter = Im, SelfWeight = Weight, Topping = Topping },
            });
            model.AddLoadCase(new LoadCase("P")).Add(new NodalLoad(node, Fz: -10));
            return model;
        }

        double? seen = null;
        var built = AnalysisModel.Build(Deck(), deckLoadWidth: (hc, lp, span, width) =>
        {
            Assert.Equal((Topping, 1.0, L, 2.4), (hc, lp, span, width));
            return (seen = 2 * hc + 2 * lp * (1 - lp / span)).Value;
        });
        Near(0.1 + 2 * (5.0 / 6), seen!.Value, relative: 1e-12);
        var a = built.Model;
        Assert.Empty(a.LoadCases[0].NodalLoads);
        Assert.Contains(built.Notes, n => n.Contains("largura efetiva"));
        foreach (var n in a.Nodes.Where(n => n.X < 1e-9 || n.X > L - 1e-9).ToList())
            a.AddSupport(new Support(n, new[] { n.X < 1e-9, true, true, true, false, false }));
        var r = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        double Line(double y) => a.Supports.Where(sp => Math.Abs(sp.Node.Y - y) < 1e-9).Sum(sp => r.Reaction(sp.Node.Id).Fz);
        var b = 0.1 + 2 * (5.0 / 6);
        Near(10, a.Supports.Sum(sp => r.Reaction(sp.Node.Id).Fz), relative: 1e-9);
        foreach (var y in new[] { 0.6, 1.0, 1.4 })
            Near(10 * 0.4 / b, Line(y), relative: 0.02);
        foreach (var y in new[] { 0.2, 1.8 })
            Near(10 * (b / 2 - 0.6) / b, Line(y), relative: 0.02);
        Assert.InRange(Line(2.2), -0.05, 0.05);

        // Sem a largura (ou num alveolar), a carga continua no nó da capa.
        Assert.Single(AnalysisModel.Build(Deck()).Model.LoadCases[0].NodalLoads);
    }

    /// <summary>
    /// Alveolar com capa em dois vãos de 6 m, com viga de aço flexível no meio (x = 6): as faixas são biapoiadas de viga a
    /// viga (ADR 00199), então a viga leva a área de influência, q·L·b, como na laje biapoiada (Martha, Análise de
    /// Estruturas, 2. ed., 2017, cap. 3: reação q·L/2 em cada apoio). Com faixas e capa contínuas sobre a viga, ela
    /// cedia e mandava carga para os apoios de fora (a viga mista do prédio de aço recebia 3/4 da área de influência).
    /// </summary>
    [Fact]
    public void Faixas_biapoiadas_de_viga_a_viga_dao_a_area_de_influencia()
    {
        var model = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(2 * L, 0, 0), new Vector3(2 * L, 2.4, 0), new Vector3(0, 2.4, 0) };
        var a1 = model.AddNode(1, L, 0, 0);
        var a2 = model.AddNode(2, L, 2.4, 0);
        // Perfil leve: com faixas contínuas, a viga cederia e descarregaria nos apoios de fora.
        model.AddMember(new Member(1, a1, a2, new Section("perfil", 1e-3, 2e-6, 2e-6, 1e-8), new Material("aço", 2e8, 0, 7.7e7)));
        model.SetPlate(new Plate(1, outline, 0.2, Concrete, 0.4)
        {
            System = new SlabSystem(SlabType.HollowCore) { Direction = new Vector3(1, 0, 0), Product = "LP 20", InertiaPerMeter = Im, SelfWeight = Weight, Topping = Topping },
        });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.GlobalZ));
        var built = AnalysisModel.Build(model);
        var a = built.Model;
        Assert.Equal(12, built.PlateRibs[1].Count); // 6 faixas cortadas na viga
        Assert.Contains(built.Notes, n => n.Contains("de viga a viga"));
        foreach (var n in a.Nodes.Where(n => n.X < 1e-9 || n.X > 2 * L - 1e-9 || (Math.Abs(n.X - L) < 1e-9 && (n.Y < 1e-9 || n.Y > 2.4 - 1e-9))))
            a.AddSupport(new Support(n, new[] { n.X < 1e-9, n.X < 1e-9 && n.Y < 1e-9, true, false, false, n.X < 1e-9 && n.Y < 1e-9 }));
        var r = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        var beam = a.Supports.Where(sp => Math.Abs(sp.Node.X - L) < 1e-9).Sum(sp => r.Reaction(sp.Node.Id).Fz);
        Near(Q * L * 2.4, beam, relative: 0.03);
    }

    /// <summary>Largura que não é múltipla da faixa (2,2 m): seis faixas de 2,2/6 m até o contorno, e a carga fecha.</summary>
    [Fact]
    public void Ultima_faixa_leva_ate_o_contorno()
    {
        var (_, built) = Build(2.2, ShellLoadDirection.LocalZ);
        var a = built.Model;
        Assert.Equal(6, built.PlateRibs[1].Count);
        var q = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        Near(Q * L * 2.2, Math.Abs(a.Nodes.Sum(n => q.Reaction(n.Id).Fz)), relative: 1e-9);
    }

    /// <summary>
    /// Alveolar inclinado (rampa de 6 m de projeção subindo 1,5 m), sem capa, com pressão normal: a força total é
    /// p·área ao longo da normal da placa, e as reações fecham com ela nas três direções (equilíbrio). Antes a pressão
    /// normal ficava fora do cálculo, só com nota (contra a segurança).
    /// </summary>
    [Fact]
    public void Pressao_normal_em_faixas_inclinadas_entra_ao_longo_da_normal()
    {
        const double rise = 1.5, width = 2.4;
        var model = new StructuralModel();
        var outline = new[] { new Vector3(0, 0, 0), new Vector3(L, 0, rise), new Vector3(L, width, rise), new Vector3(0, width, 0) };
        model.SetPlate(new Plate(1, outline, 0.2, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.HollowCore) { Direction = new Vector3(L, 0, rise), Product = "LP 20", InertiaPerMeter = Im, SelfWeight = Weight },
        });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -Q, ShellLoadDirection.LocalZ));
        var built = AnalysisModel.Build(model);
        var a = built.Model;
        Assert.DoesNotContain(built.Notes, n => n.Contains("inclinada por faixas"));
        foreach (var n in a.Nodes.Where(n => n.X < 1e-9 || n.X > L - 1e-9).ToList())
            a.AddSupport(new Support(n, new[] { true, true, true, true, false, true }));
        var r = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        var normal = Vector3.Cross(outline[1] - outline[0], outline[3] - outline[0]).Normalized();
        var area = (outline[1] - outline[0]).Length * width;
        // Aplicada = −Q·área·n (sinal da pressão normal como na laje horizontal); reações = +Q·área·n.
        Near(Q * area * normal.X, a.Nodes.Sum(n => r.Reaction(n.Id).Fx), relative: 1e-9);
        Near(Q * area * normal.Z, a.Nodes.Sum(n => r.Reaction(n.Id).Fz), relative: 1e-9);
        Near(0, a.Nodes.Sum(n => r.Reaction(n.Id).Fy), absolute: 1e-9);
    }

    /// <summary>Sem a inércia por metro, a laje fica maciça e a nota diz o que faltou.</summary>
    [Fact]
    public void Sem_inercia_fica_macica_com_nota()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, new[] { new Vector3(0, 0, 0), new Vector3(L, 0, 0), new Vector3(L, 2, 0), new Vector3(0, 2, 0) }, 0.2, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Product = "MF-75", Topping = 0.08 },
        });
        var built = AnalysisModel.Build(model);
        Assert.NotEmpty(built.Model.Shells);
        Assert.Contains(built.Notes, n => n.Contains("inércia por metro") && n.Contains("peso") && n.Contains("maciça"));
    }
}
