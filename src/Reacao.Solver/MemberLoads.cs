namespace Reacao.Solver;

/// <summary>
/// Cargas de uma barra já decompostas no sistema local. Toda carga distribuída é guardada como trecho com
/// variação linear (a uniforme é o caso particular); forças e momentos têm o mesmo tratamento.
/// </summary>
internal sealed class LocalLoadSet
{
    private readonly List<(double A, double B, double[] V1, double[] V2, bool IsMoment)> _distributed = new();
    private readonly List<(double A, double[] V, bool IsMoment)> _points = new();

    /// <summary>Variação de comprimento da barra livre (temperatura uniforme, falta de ajuste).</summary>
    public double Elongation { get; set; }

    /// <summary>Curvatura livre v″ no plano x–y, por gradiente de temperatura ao longo de y (−α·gy).</summary>
    public double FreeCurvatureXY { get; set; }

    /// <summary>Curvatura livre w″ no plano x–z, por gradiente de temperatura ao longo de z (−α·gz).</summary>
    public double FreeCurvatureXZ { get; set; }

    public bool IsEmpty =>
        _distributed.Count == 0 && _points.Count == 0 &&
        Elongation == 0 && FreeCurvatureXY == 0 && FreeCurvatureXZ == 0;

    public void AddDistributed(double a, double b, double[] v1, double[] v2, bool isMoment) =>
        _distributed.Add((a, b, v1, v2, isMoment));

    public void AddPoint(double a, double[] v, bool isMoment) => _points.Add((a, v, isMoment));

    /// <summary>Posições em que o carregamento muda (inícios e fins de trecho, cargas concentradas).</summary>
    public IEnumerable<double> Breakpoints =>
        _distributed.SelectMany(d => new[] { d.A, d.B }).Concat(_points.Select(p => p.A));

    /// <summary>
    /// Resultante das cargas aplicadas entre a extremidade inicial e a seção em <paramref name="x"/>:
    /// [Fx, Fy, Fz, Mx, My, Mz] em eixos locais, com os momentos tomados em relação ao ponto da seção.
    /// Cargas concentradas exatamente em x só entram quando <paramref name="inclusive"/> é verdadeiro.
    /// </summary>
    public double[] Before(double x, bool inclusive = false)
    {
        var r = new double[6];

        foreach (var (a, b, v1, v2, isMoment) in _distributed)
        {
            if (x <= a)
            {
                continue;
            }

            var d = Math.Min(b, x) - a;   // comprimento carregado até a seção
            var arm = x - a;              // distância do início do trecho até a seção
            for (var i = 0; i < 3; i++)
            {
                var k = (v2[i] - v1[i]) / (b - a);
                var sum = v1[i] * d + k * d * d / 2;                                        // ∫ q ds
                var first = v1[i] * (arm * d - d * d / 2) + k * (arm * d * d / 2 - d * d * d / 3); // ∫ (x − s)·q ds
                if (isMoment)
                {
                    r[3 + i] += sum;
                    continue;
                }

                r[i] += sum;
                // Momento em relação à seção: (s − x, 0, 0) × q = (0, (x − s)·qz, −(x − s)·qy)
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

        foreach (var (a, v, isMoment) in _points)
        {
            if (a > x || (a == x && !inclusive))
            {
                continue;
            }

            if (isMoment)
            {
                r[3] += v[0];
                r[4] += v[1];
                r[5] += v[2];
                continue;
            }

            r[0] += v[0];
            r[1] += v[1];
            r[2] += v[2];
            r[4] += (x - a) * v[2];
            r[5] -= (x - a) * v[1];
        }

        return r;
    }
}
