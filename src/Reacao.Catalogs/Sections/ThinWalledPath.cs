namespace Reacao.Catalogs.Sections;

/// <summary>
/// Seção aberta de parede fina formada por uma única chapa dobrada (U, U enrijecido, L, Z): centro de
/// cisalhamento e constante de empenamento pela área setorial, com a linha média de cantos vivos.
/// </summary>
internal static class ThinWalledPath
{
    /// <summary>
    /// Centro de cisalhamento (nas coordenadas da linha média), constante de empenamento Cw e o maior |ω| da área setorial
    /// normalizada pelo centro de cisalhamento (W_n, m²), que dá a tensão do empenamento σ_w = B·W_n/C_w.
    /// </summary>
    public static ((double X, double Y) ShearCenter, double Cw, double Wn) Solve(IReadOnlyList<(double X, double Y)> line, double t)
    {
        var n = line.Count;
        var len = new double[n - 1];
        double area = 0, sx = 0, sy = 0;
        for (var i = 0; i < n - 1; i++)
        {
            len[i] = double.Hypot(line[i + 1].X - line[i].X, line[i + 1].Y - line[i].Y);
            var da = t * len[i];
            area += da;
            sx += da * (line[i].X + line[i + 1].X) / 2;
            sy += da * (line[i].Y + line[i + 1].Y) / 2;
        }
        var cx = sx / area;
        var cy = sy / area;
        var x = line.Select(p => p.X - cx).ToArray();
        var y = line.Select(p => p.Y - cy).ToArray();

        // Integral do produto de duas funções lineares ao longo dos segmentos.
        double Integral(double[] f, double[] g)
        {
            double sum = 0;
            for (var i = 0; i < n - 1; i++)
                sum += t * len[i] / 6 * (2 * f[i] * g[i] + f[i] * g[i + 1] + f[i + 1] * g[i] + 2 * f[i + 1] * g[i + 1]);
            return sum;
        }

        double[] Sectorial(double px, double py)
        {
            var w = new double[n];
            for (var i = 0; i < n - 1; i++)
                w[i + 1] = w[i] + (x[i] - px) * (y[i + 1] - py) - (x[i + 1] - px) * (y[i] - py);
            return w;
        }

        var ixx = Integral(y, y);
        var iyy = Integral(x, x);
        var ixy = Integral(x, y);
        var w0 = Sectorial(0, 0); // polo no centroide
        var iwx = Integral(w0, x);
        var iwy = Integral(w0, y);
        var det = ixx * iyy - ixy * ixy;
        var xs = (iyy * iwy - ixy * iwx) / det;
        var ys = (ixy * iwy - ixx * iwx) / det;

        var ws = Sectorial(xs, ys); // polo no centro de cisalhamento
        double mean = 0;
        for (var i = 0; i < n - 1; i++) mean += t * len[i] * (ws[i] + ws[i + 1]) / 2;
        mean /= area;
        for (var i = 0; i < n; i++) ws[i] -= mean;

        return ((cx + xs, cy + ys), Integral(ws, ws), ws.Max(Math.Abs));
    }
}
