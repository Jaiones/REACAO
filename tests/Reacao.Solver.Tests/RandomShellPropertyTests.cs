using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// As mesmas propriedades de <see cref="RandomFramePropertyTests"/> em lajes, chapas dobradas e cascas sorteadas, com
/// elementos de três e quatro nós, vigas de borda, pilares e base elástica.
/// </summary>
/// <remarks>A variável de ambiente REACAO_SEMENTES aumenta o número de modelos (o CI usa o padrão).</remarks>
public sealed class RandomShellPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 40;
    private static readonly Material Concrete = new("concreto", 2.8e7, 25, 2.8e7 / 2.4, 1e-5);

    [Fact]
    public void Reacoes_equilibram_as_cargas() => Each((s, r) =>
    {
        if (s.Warped || s.Soil > 0)
        {
            return null; // empenado: a área não é a do plano; base elástica: parte da carga vai para o solo
        }

        var (f, m) = s.Applied();
        double scale = 1;
        foreach (var q in r.Reactions)
        {
            Vector3 v = new(q.Fx, q.Fy, q.Fz);
            scale += v.Length;
            f += v;
            m += new Vector3(q.Mx, q.My, q.Mz) + Vector3.Cross(s.Nodes[q.NodeId - 1], v);
        }

        return f.Length > 1e-7 * scale || m.Length > 1e-6 * scale ? $"resíduo {f.Length:G3} kN e {m.Length:G3} kN·m" : null;
    });

    [Fact]
    public void Girar_e_transladar_nao_muda_o_resultado() => Each((s, r) =>
    {
        var random = new Random(s.Seed + 1);
        double a = 6.28 * random.NextDouble(), b = s.SelfWeight ? 0 : 3 * random.NextDouble();
        Vector3 Turn(Vector3 v)
        {
            var w = new Vector3(Math.Cos(b) * v.X + Math.Sin(b) * v.Z, v.Y, -Math.Sin(b) * v.X + Math.Cos(b) * v.Z);
            return new(Math.Cos(a) * w.X - Math.Sin(a) * w.Y, Math.Sin(a) * w.X + Math.Cos(a) * w.Y, w.Z);
        }

        return Compare(r, Solve(s.Moved(Turn, new(13.7, -8.2, 5.1), 1)), Turn, 1);
    });

    [Fact]
    public void Espelhar_nao_muda_o_resultado() => Each((s, r) =>
    {
        static Vector3 Mirror(Vector3 v) => new(-v.X, v.Y, v.Z);
        return Compare(r, Solve(s.Moved(Mirror, Vector3.Zero, -1)), Mirror, -1);
    });

    [Fact]
    public void Dobrar_as_acoes_dobra_a_resposta() => Each((s, r) => Compare(r, Solve(s with { Factor = 2 }), v => v * 2, 1, 2));

    [Fact]
    public void Comecar_o_elemento_por_outro_no_nao_muda_o_resultado() => Each((s, r) => Compare(r, Solve(s.Shifted()), v => v, 1));

    [Fact]
    public void Inverter_a_face_do_elemento_nao_muda_o_resultado() => Each((s, r) => Compare(r, Solve(s.Flipped()), v => v, 1, face: -1));

    [Fact]
    public void Salvar_e_abrir_da_o_mesmo_resultado() => Each((s, r) =>
    {
        var model = ModelFile.FromJson(ModelFile.ToJson(s.Build()));
        return Compare(r, LinearStaticAnalysis.Run(model, model.LoadCases[0]), v => v, 1, tolerance: 0);
    });

    private static void Each(Func<Spec, AnalysisResult, string?> property)
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<(int, string)>();
        Parallel.For(0, Seeds, seed =>
        {
            var spec = Spec.Random(seed);
            try
            {
                if (property(spec, Solve(spec)) is { } text)
                {
                    failures.Add((seed, text));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failures.Add((seed, ex.GetType().Name + ": " + ex.Message));
            }
        });
        Assert.True(failures.IsEmpty, $"{failures.Count} de {Seeds} modelos: " + string.Join("\n", failures.OrderBy(f => f.Item1).Take(25).Select(f => $"semente {f.Item1}: {f.Item2}")));
    }

    private static AnalysisResult Solve(Spec s)
    {
        var model = s.Build();
        return LinearStaticAnalysis.Run(model, model.LoadCases[0]);
    }

    /// <summary>Nós, reações e, por casca, os invariantes dos esforços no centro (não dependem dos eixos do elemento).</summary>
    private static string? Compare(AnalysisResult a, AnalysisResult b, Func<Vector3, Vector3> map, double det, double factor = 1, double face = 1, double tolerance = 1e-6)
    {
        double du = 1e-9, dr = 1e-9, f = 1e-3, m = 1e-3;
        foreach (var d in a.Displacements)
        {
            (du, dr) = (Math.Max(du, new Vector3(d.Ux, d.Uy, d.Uz).Length), Math.Max(dr, new Vector3(d.Rx, d.Ry, d.Rz).Length));
        }

        foreach (var q in a.Reactions)
        {
            (f, m) = (Math.Max(f, new Vector3(q.Fx, q.Fy, q.Fz).Length), Math.Max(m, new Vector3(q.Mx, q.My, q.Mz).Length));
        }

        m = Math.Max(m, f); // braço de 1 m: momento residual não conta
        foreach (var d in a.Displacements)
        {
            var e = b.Displacement(d.NodeId);
            var gap = Math.Max((map(new(d.Ux, d.Uy, d.Uz)) - new Vector3(e.Ux, e.Uy, e.Uz)).Length / du, (map(new(d.Rx, d.Ry, d.Rz)) * det - new Vector3(e.Rx, e.Ry, e.Rz)).Length / dr);
            if (!(gap <= tolerance))
            {
                return $"deslocamento do nó {d.NodeId} difere de {gap:G3}";
            }
        }

        foreach (var q in a.Reactions)
        {
            var e = b.Reaction(q.NodeId);
            var gap = Math.Max((map(new(q.Fx, q.Fy, q.Fz)) - new Vector3(e.Fx, e.Fy, e.Fz)).Length / f, (map(new(q.Mx, q.My, q.Mz)) * det - new Vector3(e.Mx, e.My, e.Mz)).Length / m);
            if (!(gap <= tolerance))
            {
                return $"reação do nó {q.NodeId} difere de {gap:G3}";
            }
        }

        // O momento positivo traciona a face +z: troca de sinal quando a face do elemento troca.
        static double[] Invariants(ShellForces s) =>
        [
            s.Nx + s.Ny, Math.Sqrt((s.Nx - s.Ny) * (s.Nx - s.Ny) + 4 * s.Nxy * s.Nxy), s.Mx + s.My,
            Math.Sqrt((s.Mx - s.My) * (s.Mx - s.My) + 4 * s.Mxy * s.Mxy), Math.Sqrt(s.Qx * s.Qx + s.Qy * s.Qy),
        ];
        var shells = a.ShellResults.Keys.Select(id => (Id: id, A: Invariants(a.Shell(id)), B: Invariants(b.Shell(id)))).ToList();
        for (var c = 0; c < 5; c++)
        {
            var scale = Math.Max(1e-3, shells.Max(s => s.A.Max(Math.Abs)));
            foreach (var s in shells)
            {
                var gap = Math.Abs(factor * (c == 2 ? face * det : 1) * s.A[c] - s.B[c]) / scale;
                if (!(gap <= tolerance))
                {
                    return $"casca {s.Id}, {"N ΔN M ΔM Q".Split(' ')[c]}: {s.A[c]:G6} e {s.B[c]:G6}";
                }
            }
        }

        return null;
    }

    private sealed record Plane(int[] N, double Thickness, double[]? Pressure, ShellLoadDirection Direction, (double, double)? Temperature, (Vector3 At, Vector3 F)? Point, (int Edge, Vector3 P, Vector3 Q)? Line);

    private sealed record Spec(int Seed, List<Vector3> Nodes, List<Plane> Shells, List<(int I, int J, double Size)> Bars, List<(int Node, bool Clamped)> Supports, List<(int Node, Vector3 F, Vector3 M)> Nodal, bool SelfWeight, bool Warped, double Soil)
    {
        public double Factor { get; init; } = 1;

        /// <summary>Pressões globais entram como vetor, para o modelo girado usar a mesma carga.</summary>
        public Vector3[] Axes { get; init; } = [new(1, 0, 0), new(0, 1, 0), new(0, 0, 1)];

        public static Spec Random(int seed)
        {
            var random = new Random(seed);
            double U(double a, double b) => a + (b - a) * random.NextDouble();
            Vector3 V(double s) => new(U(-s, s), U(-s, s), U(-s, s));
            bool P(double p) => random.NextDouble() < p;

            int nx = random.Next(1, 5), ny = random.Next(1, 4);
            bool folded = P(0.4), warped = P(0.25), skew = !folded && P(0.5);
            var heights = Enumerable.Range(0, nx + 1).Select(_ => folded ? U(-0.8, 0.8) : 0).ToArray();
            var nodes = new List<Vector3>();
            for (var j = 0; j <= ny; j++)
                for (var i = 0; i <= nx; i++)
                    nodes.Add(new(i + (skew ? U(-0.2, 0.2) : 0), 1.2 * j + (skew ? U(-0.2, 0.2) : 0), heights[i] + (warped ? U(-0.1, 0.1) : 0)));

            int Id(int i, int j) => i + j * (nx + 1);
            var thickness = U(0.08, 0.3);
            var shells = new List<Plane>();
            void AddShell(params int[] n)
            {
                var p = n.Select(k => nodes[k]).ToArray();
                var center = p.Aggregate(Vector3.Zero, (a, b) => a + b) * (1.0 / p.Length);
                shells.Add(new(n, thickness, P(0.5) ? P(0.5) ? n.Select(_ => U(-20, 20)).ToArray() : [U(-20, 20)] : null, (ShellLoadDirection)random.Next(4),
                    P(0.2) ? (U(-20, 20), U(-50, 50)) : null, P(0.2) ? (center * 0.7 + p[0] * 0.3, V(30)) : null, P(0.2) ? (random.Next(n.Length), V(10), V(10)) : null));
            }

            for (var j = 0; j < ny; j++)
                for (var i = 0; i < nx; i++)
                {
                    int a = Id(i, j), b = Id(i + 1, j), c = Id(i + 1, j + 1), d = Id(i, j + 1);
                    if (P(0.7)) AddShell(a, b, c, d);
                    else { AddShell(a, b, c); AddShell(a, c, d); }
                }

            var bars = new List<(int, int, double)>();
            var supports = new Dictionary<int, bool>();
            foreach (var corner in new[] { Id(0, 0), Id(nx, 0), Id(0, ny), Id(nx, ny) })
            {
                if (P(0.4)) // pilar engastado embaixo do canto
                {
                    nodes.Add(nodes[corner] + new Vector3(0, 0, -3));
                    bars.Add((nodes.Count - 1, corner, U(0.15, 0.5)));
                    supports[nodes.Count - 1] = true;
                }
                else supports[corner] = P(0.3);
            }

            for (var i = 0; i < nx; i++)
            {
                if (P(0.3)) bars.Add((Id(i, 0), Id(i + 1, 0), U(0.15, 0.5)));
                if (P(0.2)) supports[Id(i, ny)] = P(0.3);
            }

            var nodal = Enumerable.Range(0, (nx + 1) * (ny + 1)).Where(_ => P(0.2)).Select(i => (i, V(20), V(5))).ToList();
            return new(seed, nodes, shells, bars, supports.Select(s => (s.Key, s.Value)).ToList(), nodal, P(0.5), warped, P(0.25) ? U(1e3, 5e4) : 0);
        }

        public StructuralModel Build()
        {
            var model = new StructuralModel();
            var nodes = Nodes.Select((p, i) => model.AddNode(i + 1, p.X, p.Y, p.Z)).ToList();
            var c = new LoadCase("Q", SelfWeight) { SelfWeightFactor = Factor };
            for (var i = 0; i < Shells.Count; i++)
            {
                var s = Shells[i];
                var n = s.N.Select(k => nodes[k]).ToArray();
                var shell = model.AddShell(n.Length == 3
                    ? new ShellElement(i + 1, n[0], n[1], n[2], s.Thickness, Concrete) { FoundationModulus = Soil }
                    : new ShellElement(i + 1, n[0], n[1], n[2], n[3], s.Thickness, Concrete) { FoundationModulus = Soil });
                if (s.Pressure is { } p)
                {
                    void Push(double k, ShellLoadDirection d) => c.Add(new ShellPressure(shell, k * p[0], d) { NodeValues = p.Length > 1 ? p.Select(v => k * v).ToArray() : null });
                    if (s.Direction == ShellLoadDirection.LocalZ)
                    {
                        Push(Factor, s.Direction);
                    }
                    else
                    {
                        var axis = Axes[(int)s.Direction - 1];
                        foreach (var (k, d) in new[] { (axis.X, ShellLoadDirection.GlobalX), (axis.Y, ShellLoadDirection.GlobalY), (axis.Z, ShellLoadDirection.GlobalZ) })
                        {
                            if (k != 0) Push(Factor * k, d);
                        }
                    }
                }

                if (s.Temperature is var (uniform, gradient)) c.Add(new ShellTemperature(shell, Factor * uniform, Factor * gradient));
                if (s.Point is var (at, f)) c.Add(new ShellPointLoad(shell, at, f * Factor));
                if (s.Line is var (edge, a, b)) c.Add(new ShellEdgeLoad(shell, edge, a * Factor) { ForceAtEnd = b * Factor });
            }

            for (var i = 0; i < Bars.Count; i++)
            {
                var (a, b, h) = Bars[i];
                model.AddMember(new Member(i + 1, nodes[a], nodes[b], new Section($"S{i}", h * h, h * h * h * h / 12, h * h * h * h / 12, 0.14 * h * h * h * h), Concrete));
            }

            foreach (var (node, clamped) in Supports)
            {
                model.AddSupport(new Support(nodes[node], [true, true, true, clamped, clamped, clamped], new double[6]));
            }

            foreach (var (node, f, m) in Nodal)
            {
                c.Add(new NodalLoad(nodes[node], Factor * f.X, Factor * f.Y, Factor * f.Z, Factor * m.X, Factor * m.Y, Factor * m.Z));
            }

            model.AddLoadCase(c);
            return model;
        }

        /// <summary>Resultante das ações, somada aqui e não pelo solver.</summary>
        public (Vector3 F, Vector3 M) Applied()
        {
            Vector3 f = Vector3.Zero, m = Vector3.Zero;
            void Force(Vector3 at, Vector3 v) { f += v; m += Vector3.Cross(at, v); }
            foreach (var (node, nf, nm) in Nodal)
            {
                Force(Nodes[node], nf);
                m += nm;
            }

            foreach (var (a, b, h) in Bars.Where(_ => SelfWeight))
            {
                Force((Nodes[a] + Nodes[b]) * 0.5, new Vector3(0, 0, -Concrete.UnitWeight * h * h * (Nodes[b] - Nodes[a]).Length));
            }

            var g = new[] { (-Math.Sqrt(0.6), 5.0 / 9), (0.0, 8.0 / 9), (Math.Sqrt(0.6), 5.0 / 9) };
            foreach (var s in Shells)
            {
                var p = s.N.Select(k => Nodes[k]).ToArray();
                var values = s.Pressure is null ? new double[p.Length] : s.Pressure.Length > 1 ? s.Pressure : Enumerable.Repeat(s.Pressure[0], p.Length).ToArray();
                // O triângulo é o quadrilátero com o último nó repetido.
                var q = p.Length == 4 ? p : [.. p, p[2]];
                var w = p.Length == 4 ? values : [.. values, values[2]];
                foreach (var (x, wx) in g)
                {
                    foreach (var (y, wy) in g)
                    {
                        double[] n = [(1 - x) * (1 - y) / 4, (1 + x) * (1 - y) / 4, (1 + x) * (1 + y) / 4, (1 - x) * (1 + y) / 4];
                        var at = q[0] * n[0] + q[1] * n[1] + q[2] * n[2] + q[3] * n[3];
                        var dx = ((q[1] - q[0]) * (1 - y) + (q[2] - q[3]) * (1 + y)) * 0.25;
                        var dy = ((q[3] - q[0]) * (1 - x) + (q[2] - q[1]) * (1 + x)) * 0.25;
                        var area = Vector3.Cross(dx, dy) * (wx * wy);
                        var value = n.Zip(w, (a, b) => a * b).Sum();
                        Force(at, s.Direction == ShellLoadDirection.LocalZ ? area * value : Axes[(int)s.Direction - 1] * (area.Length * value));
                        if (SelfWeight) Force(at, new Vector3(0, 0, -Concrete.UnitWeight * s.Thickness * area.Length));
                    }
                }

                if (s.Point is var (place, load)) Force(place, load);
                if (s.Line is var (edge, first, last))
                {
                    Vector3 a = p[edge], b = p[(edge + 1) % p.Length];
                    var length = (b - a).Length;
                    Force((a + b) * 0.5, first * length);
                    Force(a + (b - a) * (2.0 / 3), (last - first) * (length / 2));
                }
            }

            return (f, m);
        }

        /// <summary>O mesmo modelo levado por <paramref name="map"/> (giro ou espelho, de determinante <paramref name="det"/>) e transladado. No espelho a normal do elemento inverte.</summary>
        public Spec Moved(Func<Vector3, Vector3> map, Vector3 shift, double det) => this with
        {
            Nodes = Nodes.Select(p => map(p) + shift).ToList(),
            Axes = Axes.Select(map).ToArray(),
            Nodal = Nodal.Select(n => (n.Node, map(n.F), map(n.M) * det)).ToList(),
            Shells = Shells.Select(s => Turned(s, det) with
            {
                Point = s.Point is var (at, f) ? (map(at) + shift, map(f)) : null,
                Line = s.Line is var (e, a, b) ? (e, map(a), map(b)) : null,
            }).ToList(),
        };

        /// <summary>Ações medidas pela normal do elemento, quando ela inverte (sign = −1).</summary>
        private static Plane Turned(Plane s, double sign) => s with
        {
            Pressure = s.Direction == ShellLoadDirection.LocalZ ? s.Pressure?.Select(v => sign * v).ToArray() : s.Pressure,
            Temperature = s.Temperature is var (u, g) ? (u, sign * g) : null,
        };

        public Spec Shifted() => this with
        {
            Shells = Shells.Select((s, i) =>
            {
                int n = s.N.Length, k = 1 + i % (n - 1);
                T[] Roll<T>(T[] v) => v.Length == 1 ? v : v.Select((_, j) => v[(j + k) % n]).ToArray();
                return s with { N = Roll(s.N), Pressure = s.Pressure is null ? null : Roll(s.Pressure), Line = s.Line is var (e, a, b) ? ((e - k + n) % n, a, b) : null };
            }).ToList(),
        };

        public Spec Flipped() => this with
        {
            Shells = Shells.Select(s => Turned(s, -1) with
            {
                N = s.N.Reverse().ToArray(),
                Pressure = Turned(s, -1).Pressure?.Reverse().ToArray(),
                // O lado e, de nó e para e + 1, vira o lado n − 2 − e, percorrido ao contrário.
                Line = s.Line is var (e, a, b) ? ((2 * s.N.Length - 2 - e) % s.N.Length, b, a) : null,
            }).ToList(),
        };
    }
}
