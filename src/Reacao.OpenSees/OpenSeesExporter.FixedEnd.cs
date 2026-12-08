using Reacao.Core.Model;

namespace Reacao.OpenSees;

public static partial class OpenSeesExporter
{
    private sealed partial class Exportation
    {
        /// <summary>
        /// Barra cujo elemento do OpenSees não recebe com exatidão a carga concentrada ou em trecho: a de Timoshenko
        /// (ElasticTimoshenkoBeam ignora essas cargas) e a da ligação semirrígida (o elemento formulado em forças as
        /// integra por pontos de Gauss). Nelas a ponte leva as forças de engastamento aos nós e as devolve às pontas.
        /// Só sem rigidez geométrica: na 2ª ordem e na flambagem a carga nodal equivalente perde o efeito da carga na barra, e segue bloqueada.
        /// </summary>
        private bool UsesFixedEndLoads(MemberPlan p) => p.Kind is ElementKind.Timoshenko or ElementKind.ForceBased && !HasGeometricStiffness;

        /// <summary>Cargas concentradas da barra num caso, nos eixos locais: as próprias e os pontos de Gauss das distribuídas que não ocupam a barra inteira com valor constante.</summary>
        private static List<(double X, double[] P)> LocalPointLoads(Member m, LoadCase c)
        {
            var axes = m.LocalAxes();
            var length = m.Length;
            var points = new List<(double, double[])>();
            foreach (var l in c.PointLoads.Where(l => ReferenceEquals(l.Member, m) && l.Value != 0))
            {
                points.Add((l.Position, LocalUnit(axes, l.Direction, false).Select(u => u * l.Value).ToArray()));
            }

            foreach (var l in c.DistributedLoads.Where(l => ReferenceEquals(l.Member, m) && !IsFullUniform(l)))
            {
                var a = l.StartPosition;
                var b = l.EndPosition ?? length;
                if (b <= a)
                {
                    continue;
                }

                var u = LocalUnit(axes, l.Direction, l.Projected);
                foreach (var (xi, w) in GaussLinear)
                {
                    var t = (1 + xi) / 2;
                    var value = (l.StartValue + (l.EndValue - l.StartValue) * t) * w * (b - a) / 2;
                    points.Add((a + (b - a) * t, u.Select(x => x * value).ToArray()));
                }
            }

            return points;
        }

        /// <summary>
        /// Forças de engastamento (eixos locais, 12 valores: forças que os apoios fazem na barra biengastada) das cargas
        /// concentradas, com a deformação por cortante (Timoshenko) e as molas de flexão das pontas.
        /// </summary>
        private static double[] FixedEndForces(MemberPlan p, double e, IEnumerable<(double X, double[] P)> points)
        {
            var length = p.Member.Length;
            var timoshenko = p.Kind == ElementKind.Timoshenko;

            // Plano x-y (flexão em torno de z): v e θz = dv/dx; mola Mz. Plano x-z: w e θ' = −θy; mola My.
            double Phi(double inertia, double shearArea) => timoshenko && shearArea > 0 && p.G > 0 ? 12 * e * inertia / (p.G * shearArea * length * length) : 0;
            var xy = new Plane(length, e * p.Iz, Phi(p.Iz, p.Asy), p.Springs[1], p.Springs[3]);
            var xz = new Plane(length, e * p.Iy, Phi(p.Iy, p.Asz), p.Springs[0], p.Springs[2]);

            var f = new double[12];
            foreach (var (x, load) in points)
            {
                var a = x;
                var b = length - x;
                f[0] += -load[0] * b / length;
                f[6] += -load[0] * a / length;
                var v = xy.Forces(a, load[1]);
                f[1] += v[0];
                f[5] += v[1];
                f[7] += v[2];
                f[11] += v[3];
                var w = xz.Forces(a, load[2]);
                f[2] += w[0];
                f[4] -= w[1];
                f[8] += w[2];
                f[10] -= w[3];
            }

            return f;
        }

        /// <summary>
        /// Barra num plano (v, θ = dv/dx), biengastada por molas de rotação nas pontas (nulo = rígida, 0 = rótula).
        /// Momentos de engastamento de Timoshenko: M_A = −P·a·b·(b + φL/2)/(L²(1+φ)), M_B = P·a·b·(a + φL/2)/(L²(1+φ))
        /// (Przemieniecki, Theory of Matrix Structural Analysis, 1968, cap. 5; com φ = 0, os de Euler-Bernoulli). As
        /// molas entram por condensação das rotações internas: θ = −(K_θθ + k_s)⁻¹·F_θ.
        /// </summary>
        private sealed class Plane
        {
            private readonly double _l;
            private readonly double _phi;
            private readonly double[,] _k = new double[4, 4];
            private readonly int[] _free;
            private readonly double[,] _inverse;

            public Plane(double length, double ei, double phi, double? springStart, double? springEnd)
            {
                _l = length;
                _phi = phi;
                var l = length;
                var c = ei / ((1 + phi) * l * l * l);
                double[,] k =
                {
                    { 12, 6 * l, -12, 6 * l },
                    { 6 * l, (4 + phi) * l * l, -6 * l, (2 - phi) * l * l },
                    { -12, -6 * l, 12, -6 * l },
                    { 6 * l, (2 - phi) * l * l, -6 * l, (4 + phi) * l * l },
                };
                for (var i = 0; i < 4; i++)
                {
                    for (var j = 0; j < 4; j++)
                    {
                        _k[i, j] = c * k[i, j];
                    }
                }

                var springs = new (int Dof, double? K)[] { (1, springStart), (3, springEnd) };
                _free = springs.Where(s => s.K is not null).Select(s => s.Dof).ToArray();
                var n = _free.Length;
                var m = new double[n, n];
                for (var i = 0; i < n; i++)
                {
                    for (var j = 0; j < n; j++)
                    {
                        m[i, j] = _k[_free[i], _free[j]];
                    }

                    m[i, i] += springs.Single(s => s.Dof == _free[i]).K!.Value;
                }

                _inverse = n switch
                {
                    0 => m,
                    1 => new[,] { { 1 / m[0, 0] } },
                    _ => Invert2(m),
                };
            }

            /// <summary>Forças de engastamento (V_A, M_A, V_B, M_B) de uma carga P na direção +v em x = a.</summary>
            public double[] Forces(double a, double load)
            {
                if (load == 0)
                {
                    return new double[4];
                }

                var l = _l;
                var b = l - a;
                var den = l * l * (1 + _phi);
                var ma = -load * a * b * (b + _phi * l / 2) / den;
                var mb = load * a * b * (a + _phi * l / 2) / den;
                var vb = -(load * a + ma + mb) / l;
                var f = new[] { -load - vb, ma, vb, mb };
                if (_free.Length == 0)
                {
                    return f;
                }

                // Rotações internas soltas pelas molas e o que elas devolvem às quatro forças.
                var theta = new double[_free.Length];
                for (var i = 0; i < _free.Length; i++)
                {
                    for (var j = 0; j < _free.Length; j++)
                    {
                        theta[i] -= _inverse[i, j] * f[_free[j]];
                    }
                }

                var result = (double[])f.Clone();
                for (var r = 0; r < 4; r++)
                {
                    for (var i = 0; i < _free.Length; i++)
                    {
                        result[r] += _k[r, _free[i]] * theta[i];
                    }
                }

                return result;
            }

            private static double[,] Invert2(double[,] m)
            {
                var det = m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0];
                return new[,] { { m[1, 1] / det, -m[0, 1] / det }, { -m[1, 0] / det, m[0, 0] / det } };
            }
        }
    }
}
