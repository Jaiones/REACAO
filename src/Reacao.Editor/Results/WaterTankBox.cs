using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Concrete.Tanks;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>Uma face da peça numa direção, o maior de cada: momento que a traciona e tração no plano, de serviço (kN·m/m e kN/m), As (m²/m) e fissura (m).</summary>
public sealed record TankSide(double Moment, double Tension, double As, double Wk);

/// <summary>Parede ou fundo: x na horizontal (no fundo, ao longo de a) e y na vertical (no fundo, ao longo de b).</summary>
/// <param name="Vd">Cortante de cálculo da faixa apoiada nas duas pontas ou em balanço, kN/m: limite superior da placa.</param>
public sealed record TankPiece(TankSide InnerX, TankSide InnerY, TankSide OuterX, TankSide OuterY, double Vd, double VRd1);

/// <param name="WallA">Paredes de comprimento a.</param>
/// <param name="WallB">Paredes de comprimento b.</param>
/// <param name="LidForce">Força de serviço que cada parede passa à tampa, kN/m (γw·H²/10, faixa engastada no fundo); zero sem tampa.</param>
public sealed record WaterTankBoxResult(TankPiece WallA, TankPiece WallB, TankPiece Floor, double LidForce);

/// <summary>
/// Reservatório retangular elevado cheio de água, com paredes e fundo num modelo só de cascas (Araújo, Curso de Concreto Armado, 3. ed.,
/// v. 4, cap. 5): a pressão passa de uma parede à outra e ao fundo como tração no plano, que se soma à flexão em cada direção e face.
/// O fundo fica apoiado na vertical em todo o contorno. A tampa entra só como apoio do alto das paredes contra o empuxo.
/// shortcut: caixa apoiada em pilares só nos cantos trabalha também como viga-parede, enterrada tem o caso vazia com terra, e a de
/// várias células não entra: lançar no modelo quando a tela aceitar pressão variável em parede.
/// </summary>
public static class WaterTankBox
{
    /// <param name="a">Comprimento entre eixos ao longo de X, m.</param>
    /// <param name="b">Comprimento entre eixos ao longo de Y, m.</param>
    /// <param name="height">Altura da água acima do eixo do fundo, m.</param>
    /// <param name="cover">Da borda ao centro da barra da camada de fora, m; a outra camada fica um φ para dentro.</param>
    /// <param name="floorLoad">Carga permanente do fundo além da água (peso próprio e revestimento), kN/m².</param>
    public static WaterTankBoxResult Design(double a, double b, double height, bool lid, double wall, double floor, double cover, double diameter,
        double fck, double floorLoad, double crackLimit = WaterTankWall.DefaultCrackLimit)
    {
        if (!(a > 0 && b > 0 && height > 0 && wall > 0 && floor > 0 && floorLoad >= 0))
            throw new ArgumentException("Exige lados, altura e espessuras maiores que zero.");
        var concrete = new ConcreteDesignParameters(fck);
        var (m, walls, bottom) = Model(a, b, height, lid, wall, floor);
        var (water, dead) = (new LoadCase("água"), new LoadCase("permanente"));
        foreach (var w in walls)
            water.AddHydrostatic(w.Shells, WaterTankWall.WaterUnitWeight, height);
        foreach (var s in bottom.Shells)
        {
            water.Add(new ShellPressure(s, -WaterTankWall.WaterUnitWeight * height, ShellLoadDirection.GlobalZ));
            dead.Add(new ShellPressure(s, -floorLoad, ShellLoadDirection.GlobalZ));
        }

        var (rw, rg) = (LinearStaticAnalysis.Run(m, water), LinearStaticAnalysis.Run(m, dead));
        TankPiece Piece(PanelMesh mesh, double t, double vd)
        {
            var d = t - cover;
            var at = mesh.Nodes.Select(n => (W: rw.ShellAtNode(n.Id, mesh.Shells), G: rg.ShellAtNode(n.Id, mesh.Shells))).ToList();
            // A normal dos elementos aponta para fora: m > 0 traciona a face de dentro (−z).
            TankSide Side(Func<SlabDesignMoments, double> moment, Func<ShellForces, double> normal, double depth)
            {
                var worst = new TankSide(0, 0, 0, 0);
                foreach (var (w, g) in at)
                {
                    (double M, double N) Of(double gw, double gg) => (Math.Max(0, moment(WoodArmer.Moments(gw * w.Mx + gg * g.Mx, gw * w.My + gg * g.My, gw * w.Mxy + gg * g.Mxy))),
                        Math.Max(0, gw * normal(w) + gg * normal(g) + Math.Abs(gw * w.Nxy + gg * g.Nxy)));
                    var (s, u) = (Of(1, 1), Of(WaterTankWall.WaterGammaF, 1.4));
                    var r = WaterTankWall.Face(s.M, s.N, u.M, u.N, t, depth, diameter, concrete, crackLimit);
                    worst = new(Math.Max(worst.Moment, s.M), Math.Max(worst.Tension, s.N), Math.Max(worst.As, r.As), Math.Max(worst.Wk, r.Wk));
                }

                return worst;
            }

            var (ix, iy) = (Side(x => x.BottomX, f => f.Nx, d), Side(x => x.BottomY, f => f.Ny, d - diameter));
            var (ox, oy) = (Side(x => -x.TopX, f => f.Nx, d), Side(x => -x.TopY, f => f.Ny, d - diameter));
            var steel = new[] { ix.As, iy.As, ox.As, oy.As }.Min();
            return new(ix, iy, ox, oy, vd, SlabShear.VRd1(1, d - diameter, steel, concrete));
        }

        var strip = WaterTankWall.Forces(height, lid ? TankWallSupport.Propped : TankWallSupport.Cantilever).BaseShear * WaterTankWall.WaterGammaF;
        var under = (WaterTankWall.WaterGammaF * WaterTankWall.WaterUnitWeight * height + 1.4 * floorLoad) * Math.Min(a, b) / 2;
        return new(Piece(walls[0], wall, strip), Piece(walls[1], wall, strip), Piece(bottom, floor, under),
            lid ? WaterTankWall.WaterUnitWeight * height * height / 10 : 0);
    }

    // Caixa de cascas com as normais para fora; o contorno do fundo não desce, e as paredes seguram umas às outras.
    private static (StructuralModel Model, PanelMesh[] Walls, PanelMesh Bottom) Model(double a, double b, double c, bool lid, double wall, double floor)
    {
        var m = new StructuralModel();
        var size = Math.Max(Math.Min(a, Math.Min(b, c)) / 16, Math.Max(a, Math.Max(b, c)) / 80);
        var material = new Material("concreto", 25e6, 0, 25e6 / 2.4);
        var (side, under) = (new PanelProperties(wall, material), new PanelProperties(floor, material));
        static Vector3 V(double x, double y, double z) => new(x, y, z);
        var bottom = PanelMesher.Rectilinear(m, [V(0, 0, 0), V(0, b, 0), V(a, b, 0), V(a, 0, 0)], size, under, through: [V(a / 2, b / 2, 0)]);
        PanelMesh Side(Vector3 p, Vector3 q) =>
            PanelMesher.Rectilinear(m, [p, q, V(q.X, q.Y, c), V(p.X, p.Y, c)], size, side, through: [V((p.X + q.X) / 2, (p.Y + q.Y) / 2, c / 2)]);
        PanelMesh[] walls = [Side(V(0, 0, 0), V(a, 0, 0)), Side(V(a, 0, 0), V(a, b, 0)), Side(V(a, b, 0), V(0, b, 0)), Side(V(0, b, 0), V(0, 0, 0))];
        foreach (var n in m.Nodes)
        {
            var (x, y) = (n.X < 1e-9 || n.X > a - 1e-9, n.Y < 1e-9 || n.Y > b - 1e-9);
            var (foot, head) = (n.Z < 1e-9, lid && n.Z > c - 1e-9);
            // Sem deslocar em planta: o meio de cada lado do fundo não corre ao longo dele, por simetria.
            var (fx, fy) = (head && x || foot && y && Math.Abs(n.X - a / 2) < 1e-6, head && y || foot && x && Math.Abs(n.Y - b / 2) < 1e-6);
            if (fx || fy || foot && (x || y))
                m.AddSupport(new Support(n, [fx, fy, foot && (x || y), false, false, false]));
        }

        return (m, walls, bottom);
    }
}
