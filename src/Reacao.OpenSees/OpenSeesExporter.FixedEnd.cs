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
        /// Vale também na 2ª ordem: a rigidez geométrica dos elementos só depende dos deslocamentos dos nós, e o Reação
        /// leva as cargas da barra aos nós do mesmo jeito.
        /// </summary>
        private static bool UsesFixedEndLoads(MemberPlan p) =>
            p.Foundation is null && (p.Kind is ElementKind.Timoshenko or ElementKind.ForceBased || p.Chain is not null);

        /// <summary>Barra contínua (sem rótula nem nó duplicado) que na 2ª ordem e na flambagem vai como ElasticTimoshenkoBeam.</summary>
        private static bool IsContinuousElastic(MemberPlan p) =>
            p.Kind == ElementKind.Elastic && p.Foundation is null && p.DetachedStart is null && p.DetachedEnd is null && p.ReleaseY == 0 && p.ReleaseZ == 0
            && (p.Member.OffsetAtStart.IsZero || p.OffsetStart is not null) && (p.Member.OffsetAtEnd.IsZero || p.OffsetEnd is not null);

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

        /// <summary>A barra com a rótula do elemento (ReleaseY, ReleaseZ) como mola nula na ponta, para as forças de engastamento.</summary>
        private static MemberPlan Hinged(MemberPlan p)
        {
            double? Hinge(int code, int end, double? k) => (code & end) != 0 ? 0.0 : k;
            return p with { Springs = new[] { Hinge(p.ReleaseY, 1, p.Springs[0]), Hinge(p.ReleaseZ, 1, p.Springs[1]), Hinge(p.ReleaseY, 2, p.Springs[2]), Hinge(p.ReleaseZ, 2, p.Springs[3]) } };
        }

        /// <summary>Barra com momento, temperatura ou variação de comprimento imposta no caso.</summary>
        private static bool HasImposedLoads(Member m, LoadCase c) =>
            c.PointMoments.Any(l => ReferenceEquals(l.Member, m)) || c.DistributedMoments.Any(l => ReferenceEquals(l.Member, m))
            || c.TemperatureLoads.Any(l => ReferenceEquals(l.Member, m)) || c.Elongations.Any(l => ReferenceEquals(l.Member, m));

        /// <summary>
        /// Forças de engastamento locais (12 valores) dos momentos ao longo da barra, da temperatura e da variação de
        /// comprimento imposta, como no Reação (LocalLoadSet): alongamento livre α·T̄·L + ΔL, curvaturas livres −α·g;
        /// rótulas e molas de flexão pela barra rotulada. O OpenSees não tem essas cargas no elemento: vão aos nós e as
        /// forças voltam às pontas no resultado (ENGASTAMENTO).
        /// </summary>
        private static double[] ImposedFixedEnd(MemberPlan p, LoadCase c)
        {
            var m = p.Member;
            var length = m.Length;
            var e = m.Material.ElasticModulus;
            var axes = m.LocalAxes();
            var (xy, xz) = Planes(Hinged(p), e);
            var f = new double[12];
            void Bending(double[] v, double[] w)
            {
                f[1] += v[0];
                f[5] += v[1];
                f[7] += v[2];
                f[11] += v[3];
                f[2] += w[0];
                f[4] -= w[1];
                f[8] += w[2];
                f[10] -= w[3];
            }

            void Moment(double a, double[] moment)
            {
                f[3] += -moment[0] * (length - a) / length;
                f[9] += -moment[0] * a / length;
                // Mz gira de x para y (+v); My gira de z para x, contra +w.
                Bending(xy.Couple(a, moment[2]), xz.Couple(a, -moment[1]));
            }

            foreach (var l in c.PointMoments.Where(l => ReferenceEquals(l.Member, m)))
            {
                Moment(l.Position, LocalUnit(axes, l.Direction, false).Select(u => u * l.Value).ToArray());
            }

            foreach (var l in c.DistributedMoments.Where(l => ReferenceEquals(l.Member, m)))
            {
                var a = l.StartPosition;
                var b = l.EndPosition ?? length;
                var u = LocalUnit(axes, l.Direction, false);
                foreach (var (xi, w) in GaussLinear)
                {
                    var t = (1 + xi) / 2;
                    var value = (l.StartValue + (l.EndValue - l.StartValue) * t) * w * (b - a) / 2;
                    Moment(a + (b - a) * t, u.Select(x => x * value).ToArray());
                }
            }

            var alpha = m.Material.ThermalExpansion;
            var elongation = c.TemperatureLoads.Where(l => ReferenceEquals(l.Member, m)).Sum(l => alpha * (l.Uniform + (l.UniformAtEnd ?? l.Uniform)) / 2 * length)
                + c.Elongations.Where(l => ReferenceEquals(l.Member, m)).Sum(l => l.Value);
            var n = e * p.A * elongation / length;
            f[0] += n;
            f[6] -= n;

            var kxy = -alpha * c.TemperatureLoads.Where(l => ReferenceEquals(l.Member, m)).Sum(l => l.GradientY);
            var kxz = -alpha * c.TemperatureLoads.Where(l => ReferenceEquals(l.Member, m)).Sum(l => l.GradientZ);
            if (kxy != 0 || kxz != 0)
            {
                // Curvatura livre impedida: momento constante E·I·κ, devolvido pelas rótulas e molas.
                var mz = e * p.Iz * kxy;
                var my = e * p.Iy * kxz;
                Bending(xy.Released(new[] { 0, mz, 0, -mz }), xz.Released(new[] { 0, my, 0, -my }));
            }

            return f;
        }

        /// <summary>Os dois planos de flexão da barra (x–y com Mz, x–z com My), com cortante e molas das pontas.</summary>
        private static (Plane XY, Plane XZ) Planes(MemberPlan p, double e)
        {
            var length = p.Member.Length;
            var timoshenko = p.Kind == ElementKind.Timoshenko;
            double Phi(double inertia, double shearArea) => timoshenko && shearArea > 0 && p.G > 0 ? 12 * e * inertia / (p.G * shearArea * length * length) : 0;
            return (new Plane(length, e * p.Iz, Phi(p.Iz, p.Asy), p.Springs[1], p.Springs[3]), new Plane(length, e * p.Iy, Phi(p.Iy, p.Asz), p.Springs[0], p.Springs[2]));
        }

        /// <summary>Forças de engastamento locais da barra num caso: as da barra variável ou as das cargas concentradas.</summary>
        private double[] FixedEndLocal(MemberPlan p, LoadCase c) =>
            p.Chain is not null ? TaperedFixedEnd(p.Member, c) : FixedEndForces(p, p.Member.Material.ElasticModulus, LocalPointLoads(p.Member, c));

        /// <summary>
        /// Forças de engastamento da barra de seção variável, pelo método do Reação (MemberMatrices.FixedEndForces): a
        /// barra em balanço engastada em I, deslocamentos da ponta J pelo Princípio das Forças Virtuais integrados com a
        /// mesma quadratura (16 subtrechos × Gauss de 5 pontos entre os cortes das cargas e das seções), e a ponta
        /// fechada com a rigidez da barra (inversa da flexibilidade). Peso próprio linear entre as seções dadas.
        /// </summary>
        private static double[] TaperedFixedEnd(Member m, LoadCase c)
        {
            var axes = m.LocalAxes();
            var l = m.Length;
            var distributed = new List<(double A, double B, double[] V1, double[] V2)>();
            var points = new List<(double A, double[] V)>();
            if (c.IncludeSelfWeight)
            {
                var profile = m.SectionProfile();
                var down = LocalUnit(axes, LoadDirection.GlobalZ, false);
                for (var i = 0; i + 1 < profile.Count; i++)
                {
                    var w1 = -c.SelfWeightFactor * m.Material.UnitWeight * profile[i].Section.Area;
                    var w2 = -c.SelfWeightFactor * m.Material.UnitWeight * profile[i + 1].Section.Area;
                    distributed.Add((profile[i].Position, profile[i + 1].Position, down.Select(u => u * w1).ToArray(), down.Select(u => u * w2).ToArray()));
                }
            }

            foreach (var u in c.UniformLoads.Where(u => ReferenceEquals(u.Member, m)))
            {
                var v = LocalUnit(axes, u.Direction, u.Projected).Select(x => x * u.Value).ToArray();
                distributed.Add((0, l, v, v));
            }

            foreach (var d in c.DistributedLoads.Where(d => ReferenceEquals(d.Member, m)))
            {
                var unit = LocalUnit(axes, d.Direction, d.Projected);
                distributed.Add((d.StartPosition, d.EndPosition ?? l, unit.Select(x => x * d.StartValue).ToArray(), unit.Select(x => x * d.EndValue).ToArray()));
            }

            foreach (var p in c.PointLoads.Where(p => ReferenceEquals(p.Member, m)))
            {
                points.Add((p.Position, LocalUnit(axes, p.Direction, false).Select(x => x * p.Value).ToArray()));
            }

            var f = new double[12];
            if (distributed.Count == 0 && points.Count == 0)
            {
                return f;
            }

            // Resultante das cargas entre 0 e x, com os momentos em relação à seção x (eixos locais).
            double[] Before(double x, bool inclusive = false)
            {
                var r = new double[6];
                foreach (var (a, b, v1, v2) in distributed.Where(d => x > d.A))
                {
                    var d = Math.Min(b, x) - a;
                    var arm = x - a;
                    for (var i = 0; i < 3; i++)
                    {
                        var k = (v2[i] - v1[i]) / (b - a);
                        var sum = v1[i] * d + k * d * d / 2;
                        var first = v1[i] * (arm * d - d * d / 2) + k * (arm * d * d / 2 - d * d * d / 3);
                        r[i] += sum;
                        if (i == 2)
                        {
                            r[4] += first;
                        }
                        else if (i == 1)
                        {
                            r[5] -= first;
                        }
                    }
                }

                foreach (var (a, v) in points.Where(p => p.A < x || (p.A == x && inclusive)))
                {
                    var arm = x - a;
                    for (var i = 0; i < 3; i++)
                    {
                        r[i] += v[i];
                    }

                    r[4] += arm * v[2];
                    r[5] -= arm * v[1];
                }

                return r;
            }

            var total = Before(l, inclusive: true);
            var r0 = new[] { -total[0], -total[1], -total[2], -total[3], -(total[4] - l * total[2]), -(total[5] + l * total[1]) };
            double[] Section(double x)
            {
                var b = Before(x);
                return new[] { -(r0[0] + b[0]), -(r0[1] + b[1]), -(r0[2] + b[2]), -(r0[3] + b[3]), -(r0[4] + x * r0[2] + b[4]), -(r0[5] - x * r0[1] + b[5]) };
            }

            var stations = m.SectionProfile().Select(s => s.Position).ToArray();
            double[] Cuts(IEnumerable<double> extra) => extra.Concat(stations).Append(0.0).Append(l).Where(x => x >= 0 && x <= l).Distinct().OrderBy(x => x).ToArray();

            var tip = new double[6];
            var cuts = Cuts(distributed.SelectMany(d => new[] { d.A, d.B }).Concat(points.Select(p => p.A)));
            for (var k = 0; k + 1 < cuts.Length; k++)
            {
                foreach (var (x, w) in Quadrature(cuts[k], cuts[k + 1]))
                {
                    var s = Section(x);
                    var r = RigidityAt(m, x);
                    var arm = l - x;
                    tip[0] += w * s[0] / r[0];
                    tip[1] += w * s[5] * arm / r[2];
                    tip[2] += w * -s[4] * arm / r[1];
                    tip[4] += w * s[4] / r[1];
                    tip[5] += w * s[5] / r[2];
                    if (r[3] > 0)
                    {
                        tip[3] += w * s[3] / r[3];
                    }

                    if (r[4] > 0)
                    {
                        tip[1] += w * s[1] / r[4];
                    }

                    if (r[5] > 0)
                    {
                        tip[2] += w * s[2] / r[5];
                    }
                }
            }

            // Flexibilidade da ponta J (cortes só nas seções) e sua inversa por blocos.
            var flex = new double[6, 6];
            var sectionCuts = Cuts(Array.Empty<double>());
            for (var k = 0; k + 1 < sectionCuts.Length; k++)
            {
                foreach (var (x, w) in Quadrature(sectionCuts[k], sectionCuts[k + 1]))
                {
                    var r = RigidityAt(m, x);
                    var arm = l - x;
                    flex[0, 0] += w / r[0];
                    flex[1, 1] += w * arm * arm / r[2];
                    flex[1, 5] += w * arm / r[2];
                    flex[5, 5] += w / r[2];
                    flex[2, 2] += w * arm * arm / r[1];
                    flex[2, 4] += -w * arm / r[1];
                    flex[4, 4] += w / r[1];
                    if (r[3] > 0)
                    {
                        flex[3, 3] += w / r[3];
                    }

                    if (r[4] > 0)
                    {
                        flex[1, 1] += w / r[4];
                    }

                    if (r[5] > 0)
                    {
                        flex[2, 2] += w / r[5];
                    }
                }
            }

            var kjj = new double[6, 6];
            kjj[0, 0] = 1 / flex[0, 0];
            kjj[3, 3] = flex[3, 3] > 0 ? 1 / flex[3, 3] : 0.0;
            void Invert2(int a, int b)
            {
                var det = flex[a, a] * flex[b, b] - flex[a, b] * flex[a, b];
                kjj[a, a] = flex[b, b] / det;
                kjj[b, b] = flex[a, a] / det;
                kjj[a, b] = kjj[b, a] = -flex[a, b] / det;
            }

            Invert2(1, 5);
            Invert2(2, 4);

            // Ponta J: −K_JJ·d. Ponta I: reações do balanço mais o transporte de J (equilíbrio da barra).
            for (var i = 0; i < 6; i++)
            {
                for (var j = 0; j < 6; j++)
                {
                    f[6 + i] -= kjj[i, j] * tip[j];
                }
            }

            f[0] = r0[0] - f[6];
            f[1] = r0[1] - f[7];
            f[2] = r0[2] - f[8];
            f[3] = r0[3] - f[9];
            f[4] = r0[4] - f[10] + l * f[8];
            f[5] = r0[5] - f[11] - l * f[7];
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
            private readonly double _ei;
            private readonly double[,] _k = new double[4, 4];
            private readonly int[] _free;
            private readonly double[,] _inverse;

            public Plane(double length, double ei, double phi, double? springStart, double? springEnd)
            {
                _l = length;
                _phi = phi;
                _ei = ei;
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
                return Released(new[] { -load - vb, ma, vb, mb });
            }

            /// <summary>
            /// Forças de engastamento de um binário <paramref name="moment"/> (sentido de +θ) em x = a. Não é a derivada
            /// das forças da carga P: o par de forças deformaria a barra por cortante entre os dois pontos, e o binário
            /// não. Pelo balanço preso em A, como no Reação: só o trecho [0, a] flete (θ = M·a/EI, v = M·a·(L − a/2)/EI
            /// na ponta B), sem cortante; a ponta B é fechada pela rigidez da barra.
            /// </summary>
            public double[] Couple(double a, double moment)
            {
                if (moment == 0)
                {
                    return new double[4];
                }

                var tip = new[] { moment * a * (_l - a / 2) / _ei, moment * a / _ei };
                var f = new[] { 0.0, -moment, 0.0, 0.0 };
                for (var i = 0; i < 2; i++)
                {
                    for (var j = 0; j < 2; j++)
                    {
                        f[i] -= _k[i, 2 + j] * tip[j];
                        f[2 + i] -= _k[2 + i, 2 + j] * tip[j];
                    }
                }

                return Released(f);
            }

            /// <summary>Rotações internas soltas pelas molas e o que elas devolvem às quatro forças.</summary>
            public double[] Released(double[] f)
            {
                if (_free.Length == 0)
                {
                    return f;
                }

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
