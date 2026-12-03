namespace Reacao.OpenSees;

/// <summary>
/// Fatores de flambagem a partir das matrizes K e Kg que o OpenSees montou: os menores λ positivos de
/// (K + λ·Kg)·φ = 0, a mesma definição do <c>BucklingAnalysis</c> do Reação (Cook, Malkus e Plesha, Concepts and
/// Applications of Finite Element Analysis, 3ª ed., seção 14.5, eqs. 14.5-2 a 14.5-5).
/// <para>
/// Com K = L·Lᵀ (Cholesky), o problema vira o autovalor simétrico C·y = μ·y, C = L⁻¹·(−Kg)·L⁻ᵀ, μ = 1/λ: os fatores
/// positivos são os inversos dos μ positivos, do maior para o menor. C vai à forma tridiagonal por Householder e os
/// autovalores saem do QL com deslocamento implícito (Wilkinson e Reinsch, Handbook for Automatic Computation, vol. II,
/// 1971, rotinas tred2 e tql2, na versão do pacote JAMA, de domínio público).
/// </para>
/// </summary>
internal static class BucklingEigen
{
    /// <summary>Os primeiros <paramref name="modes"/> fatores positivos, em ordem crescente.</summary>
    /// <exception cref="InvalidOperationException">K não é positiva definida (estrutura instável).</exception>
    public static double[] Factors(double[,] k, double[,] kg, int modes)
    {
        var n = k.GetLength(0);
        var l = Cholesky(k);

        // C = L⁻¹·(−Kg)·L⁻ᵀ, simetrizada: primeiro B = L⁻¹·(−Kg), depois C = (L⁻¹·Bᵀ)ᵀ.
        var b = new double[n, n];
        for (var col = 0; col < n; col++)
        {
            for (var i = 0; i < n; i++)
            {
                var s = -0.5 * (kg[i, col] + kg[col, i]);
                for (var p = 0; p < i; p++)
                {
                    s -= l[i, p] * b[p, col];
                }

                b[i, col] = s / l[i, i];
            }
        }

        var c = new double[n, n];
        for (var row = 0; row < n; row++)
        {
            for (var i = 0; i < n; i++)
            {
                var s = b[row, i];
                for (var p = 0; p < i; p++)
                {
                    s -= l[i, p] * c[row, p];
                }

                c[row, i] = s / l[i, i];
            }
        }

        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < i; j++)
            {
                var avg = 0.5 * (c[i, j] + c[j, i]);
                c[i, j] = avg;
                c[j, i] = avg;
            }
        }

        var mu = SymmetricEigenvalues(c);
        var scale = mu.Length == 0 ? 0 : mu.Max(Math.Abs);
        return mu.Where(x => x > 1e-12 * scale).OrderByDescending(x => x).Take(modes).Select(x => 1 / x).ToArray();
    }

    private static double[,] Cholesky(double[,] a)
    {
        var n = a.GetLength(0);
        var l = new double[n, n];
        for (var j = 0; j < n; j++)
        {
            var d = a[j, j];
            for (var p = 0; p < j; p++)
            {
                d -= l[j, p] * l[j, p];
            }

            if (!(d > 0))
            {
                throw new InvalidOperationException("A matriz de rigidez do OpenSees não é positiva definida (estrutura instável ou mecanismo).");
            }

            l[j, j] = Math.Sqrt(d);
            for (var i = j + 1; i < n; i++)
            {
                var s = 0.5 * (a[i, j] + a[j, i]);
                for (var p = 0; p < j; p++)
                {
                    s -= l[i, p] * l[j, p];
                }

                l[i, j] = s / l[j, j];
            }
        }

        return l;
    }

    /// <summary>Autovalores de uma matriz simétrica (tred2 + tql2 do JAMA; os vetores são calculados e descartados).</summary>
    internal static double[] SymmetricEigenvalues(double[,] matrix)
    {
        var n = matrix.GetLength(0);
        var v = (double[,])matrix.Clone();
        var d = new double[n];
        var e = new double[n];
        if (n == 0)
        {
            return d;
        }

        // tred2: Householder até a forma tridiagonal.
        for (var j = 0; j < n; j++)
        {
            d[j] = v[n - 1, j];
        }

        for (var i = n - 1; i > 0; i--)
        {
            var scale = 0.0;
            var h = 0.0;
            for (var k = 0; k < i; k++)
            {
                scale += Math.Abs(d[k]);
            }

            if (scale == 0.0)
            {
                e[i] = d[i - 1];
                for (var j = 0; j < i; j++)
                {
                    d[j] = v[i - 1, j];
                    v[i, j] = 0.0;
                    v[j, i] = 0.0;
                }
            }
            else
            {
                for (var k = 0; k < i; k++)
                {
                    d[k] /= scale;
                    h += d[k] * d[k];
                }

                var f = d[i - 1];
                var g = Math.Sqrt(h);
                if (f > 0)
                {
                    g = -g;
                }

                e[i] = scale * g;
                h -= f * g;
                d[i - 1] = f - g;
                for (var j = 0; j < i; j++)
                {
                    e[j] = 0.0;
                }

                for (var j = 0; j < i; j++)
                {
                    f = d[j];
                    v[j, i] = f;
                    g = e[j] + v[j, j] * f;
                    for (var k = j + 1; k <= i - 1; k++)
                    {
                        g += v[k, j] * d[k];
                        e[k] += v[k, j] * f;
                    }

                    e[j] = g;
                }

                f = 0.0;
                for (var j = 0; j < i; j++)
                {
                    e[j] /= h;
                    f += e[j] * d[j];
                }

                var hh = f / (h + h);
                for (var j = 0; j < i; j++)
                {
                    e[j] -= hh * d[j];
                }

                for (var j = 0; j < i; j++)
                {
                    f = d[j];
                    g = e[j];
                    for (var k = j; k <= i - 1; k++)
                    {
                        v[k, j] -= f * e[k] + g * d[k];
                    }

                    d[j] = v[i - 1, j];
                    v[i, j] = 0.0;
                }
            }

            d[i] = h;
        }

        // Acumula as transformações (deixa a diagonal da tridiagonal em d).
        for (var i = 0; i < n - 1; i++)
        {
            v[n - 1, i] = v[i, i];
            v[i, i] = 1.0;
            var h = d[i + 1];
            if (h != 0.0)
            {
                for (var k = 0; k <= i; k++)
                {
                    d[k] = v[k, i + 1] / h;
                }

                for (var j = 0; j <= i; j++)
                {
                    var g = 0.0;
                    for (var k = 0; k <= i; k++)
                    {
                        g += v[k, i + 1] * v[k, j];
                    }

                    for (var k = 0; k <= i; k++)
                    {
                        v[k, j] -= g * d[k];
                    }
                }
            }

            for (var k = 0; k <= i; k++)
            {
                v[k, i + 1] = 0.0;
            }
        }

        for (var j = 0; j < n; j++)
        {
            d[j] = v[n - 1, j];
            v[n - 1, j] = 0.0;
        }

        v[n - 1, n - 1] = 1.0;
        e[0] = 0.0;

        // tql2: QL com deslocamento implícito.
        for (var i = 1; i < n; i++)
        {
            e[i - 1] = e[i];
        }

        e[n - 1] = 0.0;
        var ff = 0.0;
        var tst1 = 0.0;
        var eps = Math.Pow(2.0, -52.0);
        for (var l = 0; l < n; l++)
        {
            tst1 = Math.Max(tst1, Math.Abs(d[l]) + Math.Abs(e[l]));
            var m = l;
            while (m < n)
            {
                if (Math.Abs(e[m]) <= eps * tst1)
                {
                    break;
                }

                m++;
            }

            if (m > l)
            {
                var iteration = 0;
                do
                {
                    if (++iteration > 300)
                    {
                        throw new InvalidOperationException("O cálculo dos autovalores da flambagem não convergiu.");
                    }

                    var g = d[l];
                    var p = (d[l + 1] - g) / (2.0 * e[l]);
                    var r = Hypot(p, 1.0);
                    if (p < 0)
                    {
                        r = -r;
                    }

                    d[l] = e[l] / (p + r);
                    d[l + 1] = e[l] * (p + r);
                    var dl1 = d[l + 1];
                    var h = g - d[l];
                    for (var i = l + 2; i < n; i++)
                    {
                        d[i] -= h;
                    }

                    ff += h;
                    p = d[m];
                    var c = 1.0;
                    var c2 = c;
                    var c3 = c;
                    var el1 = e[l + 1];
                    var s = 0.0;
                    var s2 = 0.0;
                    for (var i = m - 1; i >= l; i--)
                    {
                        c3 = c2;
                        c2 = c;
                        s2 = s;
                        g = c * e[i];
                        h = c * p;
                        r = Hypot(p, e[i]);
                        e[i + 1] = s * r;
                        s = e[i] / r;
                        c = p / r;
                        p = c * d[i] - s * g;
                        d[i + 1] = h + s * (c * g + s * d[i]);
                        for (var k = 0; k < n; k++)
                        {
                            h = v[k, i + 1];
                            v[k, i + 1] = s * v[k, i] + c * h;
                            v[k, i] = c * v[k, i] - s * h;
                        }
                    }

                    p = -s * s2 * c3 * el1 * e[l] / dl1;
                    e[l] = s * p;
                    d[l] = c * p;
                }
                while (Math.Abs(e[l]) > eps * tst1);
            }

            d[l] += ff;
            e[l] = 0.0;
        }

        return d;
    }

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
