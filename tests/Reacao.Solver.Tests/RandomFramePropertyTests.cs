using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Propriedades que não dependem de solução conhecida, em pórticos espaciais sorteados (sementes fixas): as reações
/// equilibram as cargas somadas à parte, girar, espelhar ou mudar a origem não muda o resultado, dobrar as ações dobra a
/// resposta, os carregamentos se somam (superposição), o sentido da barra e a divisão dela não importam, um diafragma
/// rígido no nível mais alto equilibra e não depende do giro em planta, e salvar e abrir dá o mesmo modelo.
/// </summary>
/// <remarks>
/// A variável de ambiente REACAO_SEMENTES aumenta o número de modelos (o CI usa o padrão).
/// </remarks>
public sealed class RandomFramePropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 40;

    [Fact]
    public void Reacoes_equilibram_as_cargas() => Each((s, r) =>
    {
        var (f, m) = s.Applied();
        var reactions = r.Reactions.ToList();
        var forceScale = 1.0 + reactions.Sum(q => Math.Abs(q.Fx) + Math.Abs(q.Fy) + Math.Abs(q.Fz));
        var size = 1.0 + s.Nodes.Max(Norm);
        foreach (var q in reactions)
        {
            var force = new[] { q.Fx, q.Fy, q.Fz };
            f = Add(f, force);
            m = Add(m, Add(new[] { q.Mx, q.My, q.Mz }, Cross(s.Nodes[q.NodeId - 1], force)));
        }

        return Norm(f) > 1e-7 * forceScale || Norm(m) > 1e-7 * forceScale * size ? $"resíduo {Norm(f):G3} kN e {Norm(m):G3} kN·m" : null;
    });

    [Fact]
    public void Girar_e_transladar_nao_muda_o_resultado() => Each((s, r) =>
    {
        var turn = Rotation(new Random(s.Seed + 1), vertical: s.SelfWeight);
        return Same(s, r, s.Moved(turn, [13.7, -8.2, 5.1]), turn);
    });

    [Fact]
    public void Espelhar_nao_muda_o_resultado() => Each((s, r) =>
    {
        double[,] mirror = { { -1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        return Same(s, r, s.Moved(mirror, [0, 0, 0]), mirror);
    });

    [Fact]
    public void Dobrar_as_acoes_dobra_a_resposta() => Each((s, r) =>
    {
        var twice = Solve(s with { Factor = 2 });
        return Compare(r, twice, (a, d) => a.Select(x => 2 * x).ToArray(), "dobro");
    });

    [Fact]
    public void Inverter_o_sentido_das_barras_nao_muda_o_resultado() => Each((s, r) =>
        Same(s, r, s.Reversed(i => i % 3 != 0), Identity));

    [Fact]
    public void Dividir_as_barras_nao_muda_o_resultado() => Each((s, r) => Same(s, r, s.Split(), Identity, onlyNodes: true));

    [Fact]
    public void Salvar_e_abrir_da_o_mesmo_resultado() => Each((s, r) =>
    {
        var model = ModelFile.FromJson(ModelFile.ToJson(s.Build()));
        return Compare(r, LinearStaticAnalysis.Run(model, model.LoadCases[0]), (a, _) => a, "arquivo", 0);
    });

    [Fact]
    public void Segunda_ordem_nao_depende_da_direcao_nem_do_sentido() => Each((s, _) =>
    {
        var turn = Rotation(new Random(s.Seed + 1), vertical: s.SelfWeight);
        var small = s with { Factor = 0.05 };
        var moved = small.Moved(turn, [3, 4, 5]).Reversed(i => i % 2 != 0);
        AnalysisResult? Run(Spec x)
        {
            var model = x.Build();
            try
            {
                return PDeltaAnalysis.Run(model, model.LoadCases[0]);
            }
            catch (MechanismException)
            {
                return null; // passou da carga crítica: as duas têm de acusar
            }
        }

        var (a, b) = (Run(small), Run(moved));
        return a is null || b is null ? (a is null) == (b is null) ? null : "só uma das duas perdeu a estabilidade" : Compare(a, b, (v, _) => Turn(turn, v), "P-Delta", 1e-5);
    });

    [Fact]
    public void Superposicao_dos_carregamentos_na_analise_linear() => Each((s, r) =>
    {
        if (s.Bars.Any(b => b.Limit != AxialLimit.None))
        {
            return null; // tirante e escora só de um sentido: a resposta não é linear
        }

        // A: forças nos nós, peso próprio e recalques; B: só as cargas nas barras.
        var a = Solve(s with { Loads = [] });
        var b = Solve(s with { Nodal = [], SelfWeight = false, Supports = s.Supports.Select(x => x with { Settlement = new double[6] }).ToList() });
        double Scale(IEnumerable<double[]> v) => 1e-9 + v.Max(Norm);
        var du = Scale(r.Displacements.Select(d => new[] { d.Ux, d.Uy, d.Uz }));
        var dr = Scale(r.Displacements.Select(d => new[] { d.Rx, d.Ry, d.Rz }));
        foreach (var d in r.Displacements)
        {
            var (x, y) = (a.Displacement(d.NodeId), b.Displacement(d.NodeId));
            var gu = Norm([d.Ux - x.Ux - y.Ux, d.Uy - x.Uy - y.Uy, d.Uz - x.Uz - y.Uz]) / du;
            var gr = Norm([d.Rx - x.Rx - y.Rx, d.Ry - x.Ry - y.Ry, d.Rz - x.Rz - y.Rz]) / dr;
            if (Math.Max(gu, gr) > 1e-6)
            {
                return $"nó {d.NodeId}: A + B difere do total em {Math.Max(gu, gr):G3}";
            }
        }

        var f = 1e-3 + r.Reactions.Max(q => Norm([q.Fx, q.Fy, q.Fz]));
        foreach (var q in r.Reactions)
        {
            var (x, y) = (a.Reaction(q.NodeId), b.Reaction(q.NodeId));
            var gap = Norm([q.Fx - x.Fx - y.Fx, q.Fy - x.Fy - y.Fy, q.Fz - x.Fz - y.Fz]) / f;
            if (gap > 1e-6)
            {
                return $"reação do nó {q.NodeId}: A + B difere do total em {gap:G3}";
            }
        }

        return null;
    });

    [Fact]
    public void Diafragma_rigido_equilibra_e_nao_depende_do_giro_em_planta() => Each((s, _) =>
    {
        // Diafragma rígido horizontal nos nós do nível mais alto; o giro em planta e a translação não mudam o resultado.
        var top = s.Nodes.Max(p => p[2]);
        var level = s.Nodes.Select((p, i) => (p, i)).Where(x => Math.Abs(x.p[2] - top) < 1e-9).Select(x => x.i).ToList();
        if (level.Count < 2)
        {
            return null;
        }

        var d = s with { Diaphragm = level };
        AnalysisResult r;
        try
        {
            r = Solve(d);
        }
        catch (MechanismException)
        {
            return null; // o diafragma pode prender um nó só ligado por barra rotulada: fora desta propriedade
        }

        var (force, moment) = d.Applied();
        var scale = 1.0 + r.Reactions.Sum(q => Math.Abs(q.Fx) + Math.Abs(q.Fy) + Math.Abs(q.Fz));
        foreach (var q in r.Reactions)
        {
            var v = new[] { q.Fx, q.Fy, q.Fz };
            force = Add(force, v);
            moment = Add(moment, Add(new[] { q.Mx, q.My, q.Mz }, Cross(d.Nodes[q.NodeId - 1], v)));
        }

        if (Norm(force) > 1e-7 * scale || Norm(moment) > 1e-7 * scale * (1 + d.Nodes.Max(Norm)))
        {
            return $"diafragma: resíduo {Norm(force):G3} kN e {Norm(moment):G3} kN·m";
        }

        var turn = Rotation(new Random(s.Seed + 3), vertical: true);
        return Same(d, r, d.Moved(turn, [7.3, -2.1, 0]), turn);
    });

    // ---------------------------------------------------------------------------------------------- comparação

    /// <summary>Roda a propriedade em cada modelo sorteado e junta as que falham.</summary>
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

    /// <summary>Compara com o modelo transformado: nós e reações pela matriz da transformação e, por barra, os esforços na seção equivalente.</summary>
    private static string? Same(Spec s, AnalysisResult r, Spec other, double[,] turn, bool onlyNodes = false)
    {
        var q = Solve(other);
        var det = Determinant(turn);
        if (Compare(r, q, (v, vector) => Scale(Turn(turn, v), vector ? 1 : det), "nós") is { } text)
        {
            return text;
        }

        if (onlyNodes)
        {
            return null;
        }

        var (first, second) = (s.Build(), other.Build());
        double worst = 0, scale = 1;
        var where = "";
        for (var i = 0; i < s.Bars.Count; i++)
        {
            var (ma, mb) = (first.GetMember(i + 1), second.GetMember(i + 1));
            var reversed = s.Bars[i].I != other.Bars[i].I;
            foreach (var t in new[] { 0.0, 0.23, 0.5, 0.81, 1.0 })
            {
                // Nos pontos de carga concentrada o esforço salta: compara fora deles.
                if (s.Loads.Any(l => l.Bar == i && Math.Abs(l.A - t) < 1e-6))
                {
                    continue;
                }

                var x = r.InternalForcesAt(i + 1, t * ma.Length);
                var y = q.InternalForcesAt(i + 1, (reversed ? 1 - t : t) * mb.Length);
                double[] sa = [x.N, Math.Abs(x.T), Math.Sqrt(x.My * x.My + x.Mz * x.Mz), Math.Sqrt(x.Vy * x.Vy + x.Vz * x.Vz)];
                double[] sb = [y.N, Math.Abs(y.T), Math.Sqrt(y.My * y.My + y.Mz * y.Mz), Math.Sqrt(y.Vy * y.Vy + y.Vz * y.Vz)];
                for (var c = 0; c < 4; c++)
                {
                    scale = Math.Max(scale, Math.Abs(sa[c]));
                    if (Math.Abs(sa[c] - sb[c]) > worst)
                    {
                        (worst, where) = (Math.Abs(sa[c] - sb[c]), $"barra {i + 1}, t = {t}, {"N T M V".Split(' ')[c]}: {sa[c]:G6} e {sb[c]:G6}");
                    }
                }

                var (da, db) = (r.DeflectionAt(i + 1, t * ma.Length), q.DeflectionAt(i + 1, (reversed ? 1 - t : t) * mb.Length));
                var expected = Turn(turn, [da.Ux, da.Uy, da.Uz]);
                var gap = Norm(Add(expected, [-db.Ux, -db.Uy, -db.Uz]));
                if (gap > 1e-6 * (1e-3 + r.Displacements.Max(d => Norm([d.Ux, d.Uy, d.Uz])) + Norm(expected)))
                {
                    return $"flecha da barra {i + 1}, t = {t}: diferença de {gap:G3} m em {Norm(expected):G3}";
                }
            }
        }

        return worst > 1e-6 * scale ? where : null;
    }

    /// <summary>Deslocamentos e reações dos nós do primeiro modelo contra os do segundo.</summary>
    private static string? Compare(AnalysisResult a, AnalysisResult b, Func<double[], bool, double[]> map, string name, double tolerance = 1e-6)
    {
        double du = 1e-9, dr = 1e-9, f = 1e-3, m = 1e-3;
        foreach (var d in a.Displacements)
        {
            du = Math.Max(du, Norm([d.Ux, d.Uy, d.Uz]));
            dr = Math.Max(dr, Norm([d.Rx, d.Ry, d.Rz]));
        }

        foreach (var q in a.Reactions)
        {
            f = Math.Max(f, Norm([q.Fx, q.Fy, q.Fz]));
            m = Math.Max(m, Norm([q.Mx, q.My, q.Mz]));
        }

        double Gap(double[] x, double[] y, bool vector, double scale) => Norm(Add(map(x, vector), Scale(y, -1))) / scale;
        foreach (var d in a.Displacements)
        {
            var e = b.Displacement(d.NodeId);
            var gap = Math.Max(Gap([d.Ux, d.Uy, d.Uz], [e.Ux, e.Uy, e.Uz], true, du), Gap([d.Rx, d.Ry, d.Rz], [e.Rx, e.Ry, e.Rz], false, dr));
            if (!(gap <= tolerance))
            {
                return $"{name}: deslocamento do nó {d.NodeId} difere de {gap:G3}";
            }
        }

        foreach (var q in a.Reactions)
        {
            var e = b.Reaction(q.NodeId);
            var gap = Math.Max(Gap([q.Fx, q.Fy, q.Fz], [e.Fx, e.Fy, e.Fz], true, f), Gap([q.Mx, q.My, q.Mz], [e.Mx, e.My, e.Mz], false, m));
            if (!(gap <= tolerance))
            {
                return $"{name}: reação do nó {q.NodeId} difere de {gap:G3}";
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------------------------------- álgebra

    private static readonly double[,] Identity = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

    private static double Norm(double[] v) => Math.Sqrt(v.Sum(x => x * x));
    private static double[] Add(double[] a, double[] b) => a.Zip(b, (x, y) => x + y).ToArray();
    private static double[] Scale(double[] a, double k) => a.Select(x => k * x).ToArray();
    private static double Dot(double[] a, double[] b) => a.Zip(b, (x, y) => x * y).Sum();
    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    private static double[] Turn(double[,] r, double[] v) => Enumerable.Range(0, 3).Select(i => r[i, 0] * v[0] + r[i, 1] * v[1] + r[i, 2] * v[2]).ToArray();
    private static double[] Row(double[,] m, int i) => [m[i, 0], m[i, 1], m[i, 2]];
    private static double Determinant(double[,] r) => Dot(Row(r, 0), Cross(Row(r, 1), Row(r, 2)));
    private static double[] Global(Member m, double[] local) => Global(m.LocalAxes(), local);
    private static double[] Global(double[,] axes, double[] local) => Add(Add(Scale(Row(axes, 0), local[0]), Scale(Row(axes, 1), local[1])), Scale(Row(axes, 2), local[2]));

    /// <summary>Giro sorteado; com peso próprio, só em torno da vertical.</summary>
    private static double[,] Rotation(Random random, bool vertical)
    {
        double a = random.NextDouble() * 6.28, b = vertical ? 0 : random.NextDouble() * 3, c = vertical ? 0 : random.NextDouble() * 6.28;
        double[,] z = { { Math.Cos(a), -Math.Sin(a), 0 }, { Math.Sin(a), Math.Cos(a), 0 }, { 0, 0, 1 } };
        double[,] y = { { Math.Cos(b), 0, Math.Sin(b) }, { 0, 1, 0 }, { -Math.Sin(b), 0, Math.Cos(b) } };
        double[,] x = { { 1, 0, 0 }, { 0, Math.Cos(c), -Math.Sin(c) }, { 0, Math.Sin(c), Math.Cos(c) } };
        double[,] Times(double[,] p, double[,] q)
        {
            var r = new double[3, 3];
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++)
                    for (var k = 0; k < 3; k++)
                        r[i, j] += p[i, k] * q[k, j];
            return r;
        }

        return Times(z, Times(y, x));
    }

    // ---------------------------------------------------------------------------------------------- modelo sorteado

    private sealed record Bar(int I, int J, Section Section, double Roll, EndConnection Start, EndConnection End, double[] OffsetI, double[] OffsetJ, StiffnessModifiers? Modifiers, Section? Other, AxialLimit Limit, WarpingRestraint Warping);

    private enum Kind { Force, Moment, PointForce, PointMoment, Temperature, Elongation }

    /// <summary>Ação numa barra: valores V1 (em A) e V2 (em B), nos eixos locais, com A e B em fração do comprimento.</summary>
    private sealed record Load(int Bar, Kind Kind, double[] V1, double[] V2, double A = 0, double B = 1);

    private sealed record Base(int Node, bool[] Fixes, double[] Springs, double[] Settlement, double[,] Axes);

    private sealed record Spec(int Seed, List<double[]> Nodes, List<Bar> Bars, List<Base> Supports, List<Load> Loads, List<(int Node, double[] F, double[] M)> Nodal, bool SelfWeight)
    {
        private static readonly Material Steel = new("aço", 2e8, 77, 7.7e7, 1.2e-5);

        public double Factor { get; init; } = 1;

        /// <summary>Nós (pela posição na lista) de um diafragma rígido horizontal, ou nulo.</summary>
        public List<int>? Diaphragm { get; init; }

        public static Spec Random(int seed)
        {
            var random = new Random(seed);
            double U(double a, double b) => a + (b - a) * random.NextDouble();
            double[] V(double s) => [U(-s, s), U(-s, s), U(-s, s)];
            bool P(double p) => random.NextDouble() < p;
            Section S()
            {
                var a = U(2e-3, 2e-2);
                return new($"S{random.Next()}", a, U(1e-6, 4e-4), U(1e-6, 1e-4), U(1e-8, 1e-4), P(0.5) ? a * U(0.3, 0.8) : 0, P(0.5) ? a * U(0.3, 0.8) : 0, U(1e-9, 1e-6));
            }

            // Outra ponta de uma barra de altura variável: a inércia forte vai com o cubo da altura e as mesas ficam.
            static Section Taller(Section s, double k) => s with
            {
                Name = s.Name + "'", Area = s.Area * (1 + k) / 2, InertiaY = s.InertiaY * k * k * k, ShearAreaY = s.ShearAreaY, ShearAreaZ = s.ShearAreaZ * k,
            };

            int nx = random.Next(1, 4), ny = random.Next(1, 3), nz = random.Next(1, 4);
            int Id(int i, int j, int k) => i + j * nx + k * nx * ny;
            var jitter = P(0.5) ? 0.8 : 0;
            var nodes = new List<double[]>();
            for (var k = 0; k <= nz; k++)
                for (var j = 0; j < ny; j++)
                    for (var i = 0; i < nx; i++)
                        nodes.Add(Add([i * 5.0, j * 4.0, k * 3.0], V(jitter)));

            var bars = new List<Bar>();
            void AddBar(int a, int b, double released, AxialLimit limit = AxialLimit.None)
            {
                EndConnection C() => limit != AxialLimit.None ? EndConnection.Pinned
                    : P(released) ? new(My: P(0.5) ? 0 : U(100, 1e5), Mz: P(0.5) ? 0 : U(100, 1e5)) : released > 0 && P(0.05) ? new(Fz: U(1e3, 1e5)) : EndConnection.Rigid;
                var plain = limit != AxialLimit.None;
                var first = S();
                bars.Add(new(a, b, first, P(0.3) ? U(-3, 3) : 0, plain ? EndConnection.Pinned : EndConnection.Rigid, C(),
                    !plain && P(0.2) ? V(0.3) : [0, 0, 0], !plain && P(0.2) ? V(0.3) : [0, 0, 0],
                    P(0.2) ? new(U(0.5, 1), U(0.3, 1), U(0.3, 1), U(0.1, 1), U(0.5, 1), U(0.5, 1)) : null,
                    !plain && P(0.15) ? Taller(first, U(0.4, 2.5)) : null, limit, plain || P(0.8) ? WarpingRestraint.None : (WarpingRestraint)random.Next(1, 4)));
            }

            for (var k = 1; k <= nz; k++)
                for (var j = 0; j < ny; j++)
                    for (var i = 0; i < nx; i++)
                    {
                        AddBar(Id(i, j, k - 1), Id(i, j, k), 0); // pilar contínuo: sem mecanismo no nó
                        if (i > 0) AddBar(Id(i - 1, j, k), Id(i, j, k), 0.25);
                        if (j > 0) AddBar(Id(i, j - 1, k), Id(i, j, k), 0.25);
                        if (i > 0 && P(0.2)) AddBar(Id(i - 1, j, k - 1), Id(i, j, k), 0.25, P(0.5) ? AxialLimit.TensionOnly : AxialLimit.None);
                    }

            var supports = new List<Base>();
            for (var i = 0; i < nx * ny; i++)
            {
                var spring = P(0.25);
                supports.Add(new(i, Enumerable.Repeat(!spring, 6).ToArray(), spring ? Enumerable.Range(0, 6).Select(_ => U(1e3, 1e6)).ToArray() : new double[6],
                    P(0.15) ? [.. V(0.01), .. V(0.002)] : new double[6], P(0.2) ? Rotation(random, false) : Identity));
            }

            var loads = new List<Load>();
            for (var b = 0; b < bars.Count; b++)
            {
                while (P(0.5))
                {
                    var kind = (Kind)random.Next(6);
                    if (bars[b].Limit != AxialLimit.None && kind < Kind.Temperature)
                    {
                        continue;
                    }

                    var full = P(0.4);
                    double a = full ? 0 : U(0, 0.6), e = full ? 1 : U(a + 0.05, 1);
                    loads.Add(kind switch
                    {
                        Kind.Force => new(b, kind, V(20), P(0.5) ? V(20) : null!, a, e),
                        Kind.Moment => new(b, kind, V(5), P(0.5) ? V(5) : null!, a, e),
                        Kind.PointForce => new(b, kind, V(50), null!, U(0.02, 0.98)),
                        Kind.PointMoment => new(b, kind, V(20), null!, U(0.02, 0.98)),
                        Kind.Temperature => new(b, kind, [U(-30, 30), U(-50, 50), U(-50, 50)], P(0.3) ? [U(-30, 30), 0, 0] : null!),
                        _ => new(b, kind, [U(-0.005, 0.005), 0, 0], null!),
                    });
                    if (loads[^1].V2 is null)
                    {
                        loads[^1] = loads[^1] with { V2 = loads[^1].V1 };
                    }
                }
            }

            var nodal = nodes.Select((_, i) => (Node: i, F: V(50), M: V(20))).Where(_ => P(0.3)).ToList();
            return new(seed, nodes, bars, supports, loads, nodal, P(0.5));
        }

        public StructuralModel Build()
        {
            var model = new StructuralModel();
            var nodes = Nodes.Select((p, i) => model.AddNode(i + 1, p[0], p[1], p[2])).ToList();
            var members = Bars.Select((b, i) => model.AddMember(new Member(i + 1, nodes[b.I], nodes[b.J], b.Section, Steel)
            {
                RollAngle = b.Roll, ConnectionAtStart = b.Start, ConnectionAtEnd = b.End,
                OffsetAtStart = new(b.OffsetI[0], b.OffsetI[1], b.OffsetI[2]), OffsetAtEnd = new(b.OffsetJ[0], b.OffsetJ[1], b.OffsetJ[2]),
                Modifiers = b.Modifiers, SectionAtEnd = b.Other, AxialLimit = b.Limit, WarpingRestraint = b.Warping,
            })).ToList();
            var c = new LoadCase("Q", SelfWeight) { SelfWeightFactor = Factor };
            foreach (var s in Supports)
            {
                model.AddSupport(new Support(nodes[s.Node], s.Fixes, s.Springs) { Axes = ReferenceEquals(s.Axes, Identity) ? null : s.Axes });
                if (s.Settlement.Any(v => v != 0))
                {
                    var v = Scale(s.Settlement, Factor);
                    c.Add(new SupportDisplacement(nodes[s.Node], v[0], v[1], v[2], v[3], v[4], v[5]));
                }
            }

            foreach (var (node, f, m) in Nodal)
            {
                c.Add(new NodalLoad(nodes[node], Factor * f[0], Factor * f[1], Factor * f[2], Factor * m[0], Factor * m[1], Factor * m[2]));
            }

            foreach (var l in Loads)
            {
                var member = members[l.Bar];
                var length = member.Length;
                var (v1, v2) = (Scale(l.V1, Factor), Scale(l.V2, Factor));
                // Metade das barras recebe a carga nos eixos globais e metade nos locais: o resultado tem de ser o mesmo.
                var global = l.Bar % 2 == 0;
                if (global && l.Kind < Kind.Temperature)
                {
                    (v1, v2) = (Global(member, v1), Global(member, v2));
                }

                if (l.Kind == Kind.Temperature)
                {
                    c.Add(new MemberTemperatureLoad(member, v1[0], v1[1], v1[2], v2[0]));
                    continue;
                }

                if (l.Kind == Kind.Elongation)
                {
                    c.Add(new MemberElongation(member, v1[0]));
                    continue;
                }

                for (var i = 0; i < 3; i++)
                {
                    var d = (LoadDirection)(i + (global ? 3 : 0));
                    switch (l.Kind)
                    {
                        case Kind.Force when l is { A: 0, B: 1 } && v1[i] == v2[i]: c.Add(new MemberUniformLoad(member, d, v1[i])); break;
                        case Kind.Force: c.Add(new MemberDistributedLoad(member, d, v1[i], v2[i], l.A * length, l.B * length)); break;
                        case Kind.Moment: c.Add(new MemberDistributedMoment(member, d, v1[i], v2[i], l.A * length, l.B * length)); break;
                        case Kind.PointForce: c.Add(new MemberPointLoad(member, d, v1[i], l.A * length)); break;
                        default: c.Add(new MemberPointMoment(member, d, v1[i], l.A * length)); break;
                    }
                }
            }

            model.AddLoadCase(c);
            if (Diaphragm is { Count: >= 2 })
            {
                model.AddDiaphragm("D", Diaphragm.Select(i => nodes[i]).ToArray());
            }

            return model;
        }

        private double[] StartPoint(Bar b) => Add(Nodes[b.I], b.OffsetI);
        private double[] EndPoint(Bar b) => Add(Nodes[b.J], b.OffsetJ);
        private double Length(Bar b) => Norm(Add(EndPoint(b), Scale(StartPoint(b), -1)));

        private double[,] Axes(Bar b) => AxesOf(StartPoint(b), EndPoint(b), b.Roll);

        /// <summary>Resultante das ações, somada aqui e não pelo solver.</summary>
        public (double[] F, double[] M) Applied()
        {
            double[] f = [0, 0, 0], m = [0, 0, 0];
            void Force(double[] at, double[] v) { f = Add(f, v); m = Add(m, Cross(at, v)); }
            foreach (var (node, nf, nm) in Nodal)
            {
                Force(Nodes[node], nf);
                m = Add(m, nm);
            }

            for (var i = 0; i < Bars.Count; i++)
            {
                var b = Bars[i];
                double[] p = StartPoint(b), q = EndPoint(b);
                double[] At(double t) => Add(Scale(p, 1 - t), Scale(q, t));
                var (length, axes) = (Length(b), Axes(b));
                if (SelfWeight)
                {
                    // Área linear entre as pontas.
                    double a0 = b.Section.Area, a1 = (b.Other ?? b.Section).Area;
                    Force(At(0.5), [0, 0, -Steel.UnitWeight * a0 * length]);
                    Force(At(2.0 / 3), [0, 0, -Steel.UnitWeight * (a1 - a0) * length / 2]);
                }

                foreach (var l in Loads.Where(l => l.Bar == i))
                {
                    double[] v1 = Global(axes, l.V1), v2 = Global(axes, l.V2);
                    var span = (l.B - l.A) * length;
                    switch (l.Kind)
                    {
                        case Kind.Force:
                            Force(At((l.A + l.B) / 2), Scale(v1, span));
                            Force(At(l.A + (l.B - l.A) * 2 / 3), Scale(Add(v2, Scale(v1, -1)), span / 2));
                            break;
                        case Kind.Moment: m = Add(m, Scale(Add(v1, v2), span / 2)); break;
                        case Kind.PointForce: Force(At(l.A), v1); break;
                        case Kind.PointMoment: m = Add(m, v1); break;
                    }
                }
            }

            return (f, m);
        }

        private static double[,] AxesOf(double[] from, double[] to, double roll) =>
            new Member(1, new Node(1, from[0], from[1], from[2]), new Node(2, to[0], to[1], to[2]), new Section("p", 1, 1, 1, 1), Steel) { RollAngle = roll }.LocalAxes();

        /// <summary>Giro da seção que deixa o y local da barra na direção pedida.</summary>
        private static double RollFor(double[] from, double[] to, double[] y)
        {
            var probe = AxesOf(from, to, 0);
            return Math.Atan2(Dot(y, Row(probe, 2)), Dot(y, Row(probe, 1)));
        }

        /// <summary>O mesmo modelo girado ou espelhado (r) e transladado (t). O y local acompanha; o z local inverte no espelho.</summary>
        public Spec Moved(double[,] r, double[] t)
        {
            var det = Determinant(r);
            double[] Point(double[] p) => Add(Turn(r, p), t);
            var bars = Bars.Select(b => b with
            {
                OffsetI = Turn(r, b.OffsetI), OffsetJ = Turn(r, b.OffsetJ),
                Roll = RollFor(Point(StartPoint(b)), Point(EndPoint(b)), Turn(r, Row(Axes(b), 1))),
            }).ToList();
            var supports = Supports.Select(s =>
            {
                // Eixos do apoio levados pela transformação; no espelho, o terceiro inverte para a base seguir a mão direita.
                var axes = new double[3, 3];
                for (var i = 0; i < 3; i++)
                {
                    var row = Scale(Turn(r, Row(s.Axes, i)), i == 2 ? det : 1);
                    for (var j = 0; j < 3; j++)
                    {
                        axes[i, j] = row[j];
                    }
                }

                var v = s.Settlement;
                return s with { Axes = axes, Settlement = [v[0], v[1], v[2] * det, v[3] * det, v[4] * det, v[5]] };
            }).ToList();
            return this with
            {
                Nodes = Nodes.Select(Point).ToList(), Bars = bars, Supports = supports,
                Nodal = Nodal.Select(n => (n.Node, Turn(r, n.F), Scale(Turn(r, n.M), det))).ToList(),
                Loads = Loads.Select(l => l with { V1 = Signs(l.Kind, l.V1, 1, det), V2 = Signs(l.Kind, l.V2, 1, det) }).ToList(),
            };
        }

        /// <summary>Componentes locais quando o x local inverte (sx = −1) ou quando os eixos vieram de um espelho (hand = −1). O y local fica.</summary>
        private static double[] Signs(Kind kind, double[] v, int sx, double hand) => kind switch
        {
            Kind.Force or Kind.PointForce => [sx * v[0], v[1], sx * hand * v[2]],
            Kind.Moment or Kind.PointMoment => [sx * hand * v[0], hand * v[1], sx * v[2]],
            Kind.Temperature => [v[0], v[1], sx * hand * v[2]],
            _ => v,
        };

        /// <summary>O mesmo modelo com as barras escolhidas desenhadas ao contrário (e as ações delas medidas da outra ponta).</summary>
        public Spec Reversed(Func<int, bool> which) => this with
        {
            Bars = Bars.Select((b, i) => !which(i) ? b : b with
            {
                I = b.J, J = b.I, Start = b.End, End = b.Start, OffsetI = b.OffsetJ, OffsetJ = b.OffsetI,
                Section = b.Other ?? b.Section, Other = b.Other is null ? null : b.Section,
                Roll = RollFor(EndPoint(b), StartPoint(b), Row(Axes(b), 1)),
                Warping = b.Warping switch { WarpingRestraint.Start => WarpingRestraint.End, WarpingRestraint.End => WarpingRestraint.Start, var w => w },
            }).ToList(),
            Loads = Loads.Select(l =>
            {
                if (!which(l.Bar))
                {
                    return l;
                }

                double[] v1 = Signs(l.Kind, l.V1, -1, 1), v2 = Signs(l.Kind, l.V2, -1, 1);
                return l.Kind switch
                {
                    Kind.PointForce or Kind.PointMoment => l with { V1 = v1, V2 = v2, A = 1 - l.A },
                    Kind.Temperature => l with { V1 = [v2[0], v1[1], v1[2]], V2 = [v1[0], 0, 0] },
                    _ => l with { V1 = v2, V2 = v1, A = 1 - l.B, B = 1 - l.A },
                };
            }).ToList(),
        };

        /// <summary>Barras prismáticas divididas em duas num ponto sorteado, com as ações repartidas.</summary>
        public Spec Split()
        {
            var random = new Random(Seed + 7);
            var (nodes, bars, loads) = (Nodes.ToList(), Bars.ToList(), Loads.ToList());
            for (var i = 0; i < Bars.Count; i++)
            {
                var b = Bars[i];
                if (b.Limit != AxialLimit.None || b.Other is not null || b.Warping != WarpingRestraint.None || random.NextDouble() < 0.3)
                {
                    continue;
                }

                var t = 0.1 + 0.8 * random.NextDouble();
                nodes.Add(Add(Scale(StartPoint(b), 1 - t), Scale(EndPoint(b), t)));
                bars[i] = b with { J = nodes.Count - 1, End = EndConnection.Rigid, OffsetJ = [0, 0, 0] };
                bars.Add(b with { I = nodes.Count - 1, Start = EndConnection.Rigid, OffsetI = [0, 0, 0] });
                var second = bars.Count - 1;
                foreach (var l in Loads.Where(l => l.Bar == i))
                {
                    loads.Remove(l);
                    double[] V(double x) => l.B == l.A ? l.V1 : Add(Scale(l.V1, (l.B - x) / (l.B - l.A)), Scale(l.V2, (x - l.A) / (l.B - l.A)));
                    switch (l.Kind)
                    {
                        case Kind.PointForce or Kind.PointMoment:
                            loads.Add(l.A <= t ? l with { A = l.A / t } : l with { Bar = second, A = (l.A - t) / (1 - t) });
                            break;
                        case Kind.Elongation:
                            loads.Add(l with { V1 = Scale(l.V1, t), V2 = Scale(l.V1, t) });
                            loads.Add(l with { Bar = second, V1 = Scale(l.V1, 1 - t), V2 = Scale(l.V1, 1 - t) });
                            break;
                        case Kind.Temperature:
                            var middle = l.V1[0] + (l.V2[0] - l.V1[0]) * t;
                            loads.Add(l with { V2 = [middle, 0, 0] });
                            loads.Add(l with { Bar = second, V1 = [middle, l.V1[1], l.V1[2]] });
                            break;
                        default:
                            if (l.A < t)
                            {
                                loads.Add(l with { V2 = V(Math.Min(t, l.B)), A = l.A / t, B = Math.Min(t, l.B) / t });
                            }

                            if (l.B > t)
                            {
                                loads.Add(l with { Bar = second, V1 = V(Math.Max(t, l.A)), A = (Math.Max(t, l.A) - t) / (1 - t), B = (l.B - t) / (1 - t) });
                            }

                            break;
                    }
                }
            }

            return this with { Nodes = nodes, Bars = bars, Loads = loads };
        }
    }
}
