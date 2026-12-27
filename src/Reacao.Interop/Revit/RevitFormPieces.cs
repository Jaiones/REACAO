namespace Reacao.Interop.Revit;

/// <summary>Lance de pilar: retângulo em planta e alturas do pé e do topo, tudo em metros.</summary>
public sealed record RevitColumnRun(RevitSheetArea Plan, double Bottom, double Top);

/// <summary>Contas da planta de forma que não dependem do Revit: que pilares nascem e morrem, e por onde passa o corte.</summary>
public static class RevitFormPieces
{
    /// <summary>
    /// Se <paramref name="above"/> segue <paramref name="below"/>. O de cima pode ter seção menor e eixo fora do eixo do de baixo, desde que
    /// as seções se sobreponham; entre um e outro cabe a altura da viga.
    /// </summary>
    public static bool Follows(RevitColumnRun above, RevitColumnRun below)
    {
        ArgumentNullException.ThrowIfNull(above);
        ArgumentNullException.ThrowIfNull(below);
        const double Beam = 1.0, Step = 0.1;
        return above.Top > below.Top + Step && above.Bottom < below.Top + Beam && above.Bottom > below.Bottom + Step && RevitSheetLayout.Touches(above.Plan, below.Plan, -0.01);
    }

    /// <summary>Se o lance nasce (não há outro embaixo) e se morre (não há outro em cima).</summary>
    public static (bool Born, bool Dies) Ends(RevitColumnRun column, IEnumerable<RevitColumnRun> others)
    {
        var line = others.ToList();
        return (!line.Exists(o => Follows(column, o)), !line.Exists(o => Follows(o, column)));
    }

    /// <summary>
    /// Posição do corte entre <paramref name="from"/> e <paramref name="to"/>: no vão livre mais perto do centro, para não passar por dentro de
    /// uma viga nem de um pilar, e fora do meio dele, onde ficam os números das cotas e o nome da laje. Sem vão livre, o centro.
    /// </summary>
    /// <param name="blocked">Trechos ocupados por vigas paralelas ao corte e por pilares.</param>
    /// <param name="roomy">Vão em que o corte ainda deixa lugar para o nome das vigas que ele atravessa; só se não houver, serve um menor.</param>
    public static double CutAt(double from, double to, IEnumerable<(double From, double To)> blocked, double roomy = 0)
    {
        var center = (from + to) / 2;
        return Free(from, to, blocked).OrderBy(f => f.To - f.From < roomy).ThenBy(f => Math.Abs((f.From + f.To) / 2 - center)).Select(f => f.From + 0.65 * (f.To - f.From)).Append(center).First();
    }

    /// <summary>Vãos livres, de mais de 30 cm em metros, entre os trechos ocupados.</summary>
    public static IReadOnlyList<(double From, double To)> Free(double from, double to, IEnumerable<(double From, double To)> blocked, double least = 0.3)
    {
        var (free, reached) = (new List<(double, double)>(), from);
        foreach (var (start, end) in blocked.OrderBy(b => b.From).Append((to, to)))
        {
            if (Math.Min(start, to) - reached > least)
                free.Add((reached, Math.Min(start, to)));
            reached = Math.Max(reached, end);
        }

        return free;
    }

    /// <summary>
    /// Peças que entram na cadeia de cotas, na ordem dela, com a largura de cada uma: primeiro as mais perto da linha de cota, depois as das
    /// outras filas que não ficam atrás de nenhuma dessas.
    /// </summary>
    /// <param name="spans">Começo e fim da peça ao longo da cadeia e distância até a linha de cota.</param>
    /// <returns>Posições em <paramref name="spans"/>.</returns>
    public static IReadOnlyList<int> InChain(IReadOnlyList<(double From, double To, double Away)> spans)
    {
        ArgumentNullException.ThrowIfNull(spans);
        const double Touching = 0.01;
        var kept = new List<int>();
        foreach (var i in Enumerable.Range(0, spans.Count).OrderBy(i => spans[i].Away))
        {
            if (kept.TrueForAll(k => spans[i].To < spans[k].From - Touching || spans[i].From > spans[k].To + Touching))
                kept.Add(i);
        }

        return [.. kept.OrderBy(i => spans[i].From)];
    }

    /// <summary>
    /// Quanto o número do trecho <paramref name="index"/> da cadeia anda, em milímetros de papel, para nenhum eixo passar por ele: dentro do
    /// próprio trecho, se couber; senão, para o lado de fora, sobre o vizinho mais comprido ou além da ponta. Zero se nenhum eixo o corta.
    /// </summary>
    /// <param name="widths">Comprimento de cada trecho.</param>
    /// <param name="text">Largura do número.</param>
    /// <param name="axes">Eixos que atravessam a cadeia, medidos do começo do trecho.</param>
    public static double Aside(IReadOnlyList<double> widths, int index, double text, IReadOnlyList<double> axes)
    {
        ArgumentNullException.ThrowIfNull(widths);
        ArgumentNullException.ThrowIfNull(axes);
        const double Clear = 0.7;
        var (width, reach) = (widths[index], text / 2 + Clear);
        bool Cut(double shift) => axes.Any(a => Math.Abs(a - width / 2 - shift) < reach - 1e-9);
        if (!Cut(0))
            return 0;
        double Room(int i) => i < 0 || i >= widths.Count ? double.MaxValue : widths[i];
        var way = Room(index + 1) >= Room(index - 1) ? 1 : -1;
        var within = axes.SelectMany(a => new[] { a - width / 2 + reach, a - width / 2 - reach }).Where(s => Math.Abs(s) + reach <= width / 2);
        return within.Append(way * (width / 2 + reach)).Append(-way * (width / 2 + reach)).Where(s => !Cut(s)).Append(0).First();
    }

    /// <summary>Seção em centímetros como no desenho de forma, "15x45" ou "ø30", de medidas em metros; nulo na que não é retangular nem redonda.</summary>
    public static string? SectionText(RevitSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        static string Cm(double meters) => (meters * 100).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        return section.Shape switch
        {
            RevitShape.Rectangle when section is { Width: > 0, Height: > 0 } => $"{Cm(section.Width)}x{Cm(section.Height)}",
            RevitShape.Round when section.Height > 0 => $"ø{Cm(section.Height)}",
            _ => null,
        };
    }
}
