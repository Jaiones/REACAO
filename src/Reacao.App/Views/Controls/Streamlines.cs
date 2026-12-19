namespace Reacao.App.Views.Controls;

/// <summary>
/// Linhas de corrente num corte do túnel virtual, nas coordenadas 2D do corte (m). As velocidades amostradas (centros
/// das faces do corte, sem malha regular) vão para uma grade de células com a média de cada uma; as linhas partem da
/// borda por onde o vento entra e seguem a velocidade (ponto médio, passo de meia célula) até sair da grade, cair numa
/// célula vazia (dentro da edificação) ou parar.
/// </summary>
public static class Streamlines
{
    public static IReadOnlyList<IReadOnlyList<(double X, double Y)>> Trace(IReadOnlyList<(double X, double Y)> points,
        IReadOnlyList<(double X, double Y)> velocities, int seeds = 24)
    {
        var n = points.Count;
        if (n < 4 || velocities.Count != n)
            return [];
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X), minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        var (w, h) = (maxX - minX, maxY - minY);
        if (w <= 0 || h <= 0)
            return [];
        var cell = 1.5 * Math.Sqrt(w * h / n); // umas duas amostras por célula
        int nx = Math.Max(1, (int)Math.Ceiling(w / cell)), ny = Math.Max(1, (int)Math.Ceiling(h / cell));
        var sum = new (double X, double Y, int N)[nx, ny];
        (int I, int J) Cell(double x, double y) => (Math.Clamp((int)((x - minX) / cell), 0, nx - 1), Math.Clamp((int)((y - minY) / cell), 0, ny - 1));
        for (var k = 0; k < n; k++)
        {
            var (i, j) = Cell(points[k].X, points[k].Y);
            sum[i, j] = (sum[i, j].X + velocities[k].X, sum[i, j].Y + velocities[k].Y, sum[i, j].N + 1);
        }

        (double X, double Y)? V(double x, double y)
        {
            if (x < minX || x > maxX || y < minY || y > maxY)
                return null;
            var (i, j) = Cell(x, y);
            var s = sum[i, j];
            return s.N == 0 ? null : (s.X / s.N, s.Y / s.N);
        }

        // Borda de entrada pela velocidade média: a de menor x (vento em +x) e assim por diante.
        var (mx, my) = (velocities.Average(v => v.X), velocities.Average(v => v.Y));
        var alongX = Math.Abs(mx) >= Math.Abs(my);
        var lines = new List<IReadOnlyList<(double X, double Y)>>();
        var step = cell / 2;
        var maxSteps = 4 * (nx + ny) * 2;
        for (var s = 0; s < seeds; s++)
        {
            var f = (s + 0.5) / seeds;
            var p = alongX
                ? (X: mx >= 0 ? minX + 1e-9 : maxX - 1e-9, Y: minY + f * h)
                : (X: minX + f * w, Y: my >= 0 ? minY + 1e-9 : maxY - 1e-9);
            var line = new List<(double X, double Y)> { p };
            for (var k = 0; k < maxSteps; k++)
            {
                if (V(p.X, p.Y) is not { } v1 || Math.Sqrt(v1.X * v1.X + v1.Y * v1.Y) is var s1 && s1 < 1e-9)
                    break;
                var mid = (X: p.X + v1.X / s1 * step / 2, Y: p.Y + v1.Y / s1 * step / 2);
                if (V(mid.X, mid.Y) is not { } v2 || Math.Sqrt(v2.X * v2.X + v2.Y * v2.Y) is var s2 && s2 < 1e-9)
                    break;
                p = (p.X + v2.X / s2 * step, p.Y + v2.Y / s2 * step);
                if (p.X < minX || p.X > maxX || p.Y < minY || p.Y > maxY)
                    break;
                line.Add(p);
            }

            if (line.Count > 2)
                lines.Add(line);
        }

        return lines;
    }
}
