using Reacao.Codes.Memorial;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

// Memorial rastreável do vento (WindGeneration.Memorial da frente Vento): perfil de S2, Vk e q pela cota e, por direção
// e pano, a tabela de origem, a zona, o Ce médio e o q médio, para conferir um caso inteiro à mão.
public static partial class ProjectMemorial
{
    private static WindMemorial? WindMemorialOf(StructuralModel model)
    {
        if (model.Wind is not { } w || w.Validate().Count > 0)
            return null;
        try
        {
            return WindCaseGenerator.Generate(model).Memorial;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null; // geometria que o gerador não trata: o capítulo fica com os dados e os casos gravados
        }
    }

    /// <summary>
    /// Prancha do vento: uma planta por direção com cada pano (cobertura como polígono, parede como traço no contorno),
    /// o Ce médio e a pressão externa Ce·q, para conferir à mão; vermelho empurra para dentro, azul é sucção.
    /// </summary>
    internal static IReadOnlyList<string> WindFigures(StructuralModel model)
    {
        if (WindMemorialOf(model) is not { } memorial || memorial.Panels.Count == 0)
            return [];
        var panels = memorial.Panels.Select(t => t.Panel).Distinct().Select(model.FindLoadPanel).OfType<LoadPanel>().ToList();
        var pts = panels.SelectMany(p => p.Outline).ToList();
        var (x0, x1, y0, y1) = (pts.Min(p => p.X), pts.Max(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.Y));
        const double Size = 420, Margin = 110;
        var scale = Size / Math.Max(Math.Max(x1 - x0, y1 - y0), 1e-6);
        var (w, hgt) = ((x1 - x0) * scale + 2 * Margin, (y1 - y0) * scale + 2 * Margin);
        // Coordenadas do SVG sempre com ponto: com vírgula ("372,5") o polígono vira outro e o texto sai do lugar.
        string X(double x) => ((x - x0) * scale + Margin).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        string Y(double y) => ((y1 - y) * scale + Margin).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture); // y para cima na planta
        string Color(double ce) => ce >= 0 ? "#c0392b" : "#2471a3";
        string Fill(double ce) => ce >= 0 ? "#f4d6d3" : "#d6e4ef"; // cores claras, sem transparência (o PDF desenha só cor cheia)
        var figures = new List<string>();
        foreach (var d in memorial.Panels.GroupBy(t => t.Direction))
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(System.FormattableString.Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w:0.#} {hgt + 30:0.#}\" width=\"{w:0.#}\" font-size=\"10\">"));
            sb.Append("<text x=\"8\" y=\"16\" font-size=\"13\">").Append(E($"Vento a {N(d.Key, "0")}° — Ce médio e pressão externa Ce·q (kN/m²)")).Append("</text>");
            // seta do vento na legenda, no canto de cima à direita
            var rad = d.Key * Math.PI / 180;
            var (ux, uy) = (Math.Cos(rad), -Math.Sin(rad));
            var (cx, cy) = (w - 40, 34.0);
            sb.Append(System.FormattableString.Invariant($"<line x1=\"{cx - ux * 16:0.#}\" y1=\"{cy - uy * 16:0.#}\" x2=\"{cx + ux * 16:0.#}\" y2=\"{cy + uy * 16:0.#}\" stroke=\"black\" stroke-width=\"2\"/>"));
            var (hx, hy) = (cx + ux * 16, cy + uy * 16); // ponta da seta: triângulo
            sb.Append(System.FormattableString.Invariant($"<polygon points=\"{hx + ux * 6:0.#},{hy + uy * 6:0.#} {hx - uy * 4:0.#},{hy + ux * 4:0.#} {hx + uy * 4:0.#},{hy - ux * 4:0.#}\" fill=\"black\"/><text x=\"{cx:0.#}\" y=\"{cy + 30:0.#}\" text-anchor=\"middle\">vento</text>"));
            var walls = new List<(string Key, int Panel, string Value, string Color, double X, double Y, string Anchor, double Out, double Ce, double CeQ)>();
            foreach (var t in d.GroupBy(t => t.Panel).Select(g => g.First()))
            {
                if (model.FindLoadPanel(t.Panel) is not { } panel) continue;
                var o = panel.Outline;
                if (Math.Abs(PlaneGeometry.Normal(o).Z) > 0.05)
                {
                    var poly = string.Join(" ", o.Select(p => $"{X(p.X)},{Y(p.Y)}"));
                    sb.Append($"<polygon points=\"{poly}\" fill=\"{Fill(t.Ce)}\" stroke=\"#555\" stroke-width=\"0.6\"/>");
                    // Panos horizontais um sobre o outro (pisos escolhidos para o vento) dividem o rótulo como as paredes.
                    var (px, py) = ((o.Average(p => p.X) - x0) * scale + Margin, (y1 - o.Average(p => p.Y)) * scale + Margin);
                    walls.Add((System.FormattableString.Invariant($"{px:0}|{py:0}"), t.Panel, $"{N(t.Ce, "0.00")} · {N(t.Ce * t.Q, "0.00")}", Color(t.Ce), px, py, "middle", 1, t.Ce, t.Ce * t.Q));
                }
                else
                {
                    var a = o.MinBy(p => p.X + p.Y * 1e-3)!; var b = o.MaxBy(p => p.X + p.Y * 1e-3)!;
                    if (Math.Abs(b.X - a.X) < 1e-6) { a = o.MinBy(p => p.Y)!; b = o.MaxBy(p => p.Y)!; }
                    sb.Append($"<line x1=\"{X(a.X)}\" y1=\"{Y(a.Y)}\" x2=\"{X(b.X)}\" y2=\"{Y(b.Y)}\" stroke=\"{Color(t.Ce)}\" stroke-width=\"4\"/>");
                    var n = PlaneGeometry.Normal(o);
                    var (mx, my) = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    var away = (mx - (x0 + x1) / 2) * n.X + (my - (y0 + y1) / 2) * n.Y >= 0 ? 1 : -1; // rótulo do lado de fora
                    var side = Math.Abs(n.X) > 0.5;
                    var (lx, ly) = ((mx - x0) * scale + Margin + away * n.X * 8, (y1 - my) * scale + Margin - away * n.Y * 14 + (side ? 3 : 4));
                    var anchor = !side ? "middle" : away * n.X > 0 ? "start" : "end";
                    walls.Add((System.FormattableString.Invariant($"{lx:0}|{ly:0}"), t.Panel, $"{N(t.Ce, "0.00")} · {N(t.Ce * t.Q, "0.00")}", Color(t.Ce), lx, ly, anchor, -away * n.Y, t.Ce, t.Ce * t.Q));
                }
            }

            // Paredes de vários pavimentos caem no mesmo traço da planta: um rótulo por valor, com os panos juntos, em vez de
            // vários textos um sobre o outro (prédio de 5 pavimentos).
            static string Names(IEnumerable<int> panels)
            {
                var ids = panels.Order().ToList();
                return ids.Count <= 3 ? string.Join(", ", ids.Select(i => $"P{i}")) : $"P{ids[0]}…P{ids[^1]} ({ids.Count} panos)";
            }

            string Range(IEnumerable<double> v)
            {
                var (lo, hi) = (N(v.MinBy(Math.Abs), "0.00"), N(v.MaxBy(Math.Abs), "0.00"));
                return lo == hi ? lo : $"{lo}…{hi}";
            }

            var spots = walls.GroupBy(x => x.Key).Select(spot =>
            {
                var lines = spot.GroupBy(x => x.Value).Select(same => (Text: $"{Names(same.Select(x => x.Panel))}: {same.Key}", same.First().Color)).ToList();
                // Prédio alto: um valor por pavimento empilharia dezenas de linhas sobre o título; fica uma linha por sinal com
                // a faixa (cada pano está na tabela de coeficientes do memorial técnico).
                // Nas laterais o texto cresce para fora da folha: os panos numa linha e a faixa na de baixo.
                if (lines.Count > 2)
                    lines = [.. spot.GroupBy(x => x.Ce >= 0).SelectMany(g => (IEnumerable<(string, string)>)(spot.First().Anchor == "middle"
                        ? [($"{Names(g.Select(x => x.Panel))}: {Range(g.Select(x => x.Ce))} · {Range(g.Select(x => x.CeQ))}", g.First().Color)]
                        : [($"{Names(g.Select(x => x.Panel))}:", g.First().Color), ($"{Range(g.Select(x => x.Ce))} · {Range(g.Select(x => x.CeQ))}", g.First().Color)]))];
                return (First: spot.First(), Lines: lines);
            }).ToList();
            // Traços de cima e de baixo um ao lado do outro: cada rótulo vai para a primeira linha para fora onde não toca o
            // vizinho (largura estimada de 5,3 px por caractere na fonte de 10 px).
            var row = new Dictionary<string, int>();
            foreach (var edge in spots.Where(x => x.First.Anchor == "middle" && Math.Abs(x.First.Out) > 0.5).GroupBy(x => (Math.Round(x.First.Y), Math.Sign(x.First.Out))))
            {
                var ends = new List<double>(); // fim do último rótulo em cada linha
                foreach (var spot in edge.OrderBy(x => x.First.X))
                {
                    var width = spot.Lines.Max(l => l.Text.Length) * 5.3;
                    var (from, to) = (spot.First.X - width / 2, spot.First.X + width / 2);
                    var k = 0;
                    while (Enumerable.Range(k, spot.Lines.Count).Any(r => r < ends.Count && ends[r] + 6 > from))
                        k++;
                    for (var r = k; r < k + spot.Lines.Count; r++)
                    {
                        while (ends.Count <= r) ends.Add(double.MinValue);
                        ends[r] = to;
                    }

                    row[spot.First.Key] = k;
                }
            }

            foreach (var (f, lines) in spots)
            {
                var k = row.GetValueOrDefault(f.Key);
                var step = Math.Abs(f.Out) > 0.5 ? 11 * Math.Sign(f.Out) : 11; // de cima para cima, de baixo para baixo; nas laterais, para baixo
                foreach (var (text, color) in lines)
                    sb.Append(System.FormattableString.Invariant($"<text x=\"{f.X:0.#}\" y=\"{f.Y + step * k++:0.#}\" text-anchor=\"{f.Anchor}\" fill=\"{color}\">")).Append(E(text)).Append("</text>");
            }
            sb.Append(System.FormattableString.Invariant($"<text x=\"8\" y=\"{hgt + 6:0.#}\">")).Append(E("Pano: Ce médio · Ce·q. Cobertura em polígonos, paredes em traços no contorno.")).Append("</text>");
            sb.Append(System.FormattableString.Invariant($"<text x=\"8\" y=\"{hgt + 20:0.#}\">")).Append(E("Vermelho empurra para dentro, azul é sucção; a interna Cpi·q soma-se em cada caso.")).Append("</text>");
            sb.Append("</svg>");
            figures.Add(sb.ToString());
            if (WindElevation(model, d.Key, d.GroupBy(t => t.Panel).Select(g => g.First()).ToList(), Color) is { Length: > 0 } cut)
                figures.Add(cut);
        }
        return figures;
    }

    /// <summary>
    /// Corte no plano do vento: os panos projetados na direção do vento (horizontal) e na cota z, com o vento da esquerda
    /// para a direita. Paredes paralelas ao vento ficam de fora (vistas de frente, cobririam o desenho).
    /// </summary>
    private static string WindElevation(StructuralModel model, double angle, IReadOnlyList<WindPanelTrace> traces, Func<double, string> color)
    {
        var rad = angle * Math.PI / 180;
        var (ux, uy) = (Math.Cos(rad), Math.Sin(rad));
        var shapes = traces
            .Select(t => (t, panel: model.FindLoadPanel(t.Panel)))
            .Where(x => x.panel is not null)
            .Select(x => (x.t, n: PlaneGeometry.Normal(x.panel!.Outline), pts: x.panel!.Outline.Select(p => (u: p.X * ux + p.Y * uy, z: p.Z)).ToList()))
            .Where(x => Math.Abs(x.n.Z) > 0.05 || Math.Abs(x.n.X * ux + x.n.Y * uy) > 0.5)
            .ToList();
        if (shapes.Count == 0)
            return "";
        var all = shapes.SelectMany(s => s.pts).ToList();
        var (u0, u1, z0, z1) = (all.Min(p => p.u), all.Max(p => p.u), all.Min(p => p.z), all.Max(p => p.z));
        const double Size = 420, Margin = 110;
        var scale = Size / Math.Max(Math.Max(u1 - u0, z1 - z0), 1e-6);
        var (w, h) = ((u1 - u0) * scale + 2 * Margin, (z1 - z0) * scale + 2 * Margin);
        double U(double u) => (u - u0) * scale + Margin;
        double Z(double z) => (z1 - z) * scale + Margin;
        var (cu, cz) = ((u0 + u1) / 2, (z0 + z1) / 2);
        var arrowY = Z(z0) + 30; // abaixo da linha do terreno: na altura das paredes a seta cobria os rótulos empilhados
        var sb = new System.Text.StringBuilder();
        sb.Append(System.FormattableString.Invariant($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w:0.#} {h + 30:0.#}\" width=\"{w:0.#}\" font-size=\"10\">"));
        sb.Append("<text x=\"8\" y=\"16\" font-size=\"13\">").Append(E($"Vento a {N(angle, "0")}° — corte no plano do vento")).Append("</text>");
        sb.Append(System.FormattableString.Invariant($"<line x1=\"{Margin - 70:0.#}\" y1=\"{arrowY:0.#}\" x2=\"{Margin - 30:0.#}\" y2=\"{arrowY:0.#}\" stroke=\"black\" stroke-width=\"2\"/><polygon points=\"{Margin - 24:0.#},{arrowY:0.#} {Margin - 32:0.#},{arrowY - 4:0.#} {Margin - 32:0.#},{arrowY + 4:0.#}\" fill=\"black\"/><text x=\"{Margin - 50:0.#}\" y=\"{arrowY - 8:0.#}\" text-anchor=\"middle\">vento</text>"));
        sb.Append(System.FormattableString.Invariant($"<line x1=\"{U(u0) - 20:0.#}\" y1=\"{Z(z0):0.#}\" x2=\"{U(u1) + 20:0.#}\" y2=\"{Z(z0):0.#}\" stroke=\"#555\" stroke-width=\"0.6\"/>"));
        // cada pano projetado vira um traço, do ponto mais baixo-à-esquerda ao mais alto-à-direita no corte;
        // panos que caem no mesmo traço (águas em fila, oitões) dividem um rótulo
        var lines = shapes.Select(x =>
        {
            var a = x.pts.MinBy(p => p.u * 1e3 + p.z); var b = x.pts.MaxBy(p => p.u * 1e3 + p.z);
            if (Math.Abs(b.u - a.u) < 1e-6) { a = x.pts.MinBy(p => p.z); b = x.pts.MaxBy(p => p.z); }
            return (x.t, x.n, a, b, key: System.FormattableString.Invariant($"{U(a.u):0} {Z(a.z):0} {U(b.u):0} {Z(b.z):0} {x.t.Ce >= 0}"));
        }).GroupBy(x => x.key);
        foreach (var g in lines)
        {
            var (_, n, a, b, _) = g.First();
            var ce = g.First().t.Ce;
            sb.Append(System.FormattableString.Invariant($"<line x1=\"{U(a.u):0.#}\" y1=\"{Z(a.z):0.#}\" x2=\"{U(b.u):0.#}\" y2=\"{Z(b.z):0.#}\" stroke=\"{color(ce)}\" stroke-width=\"4\"/>"));
            var (mu, mz) = ((a.u + b.u) / 2, (a.z + b.z) / 2);
            var (nu, nz) = (n.X * ux + n.Y * uy, n.Z);
            var len = Math.Max(Math.Sqrt(nu * nu + nz * nz), 1e-9);
            (nu, nz) = (nu / len, nz / len);
            if ((mu - cu) * nu + (mz - cz) * nz < 0) (nu, nz) = (-nu, -nz); // rótulo do lado de fora
            var anchor = Math.Abs(nu) < 0.5 ? "middle" : nu > 0 ? "start" : "end";
            var row = 0;
            foreach (var t in g.Select(x => x.t))
            {
                var (lx, ly) = (U(mu) + nu * 10, Z(mz) - nz * 16 + 3 + (Math.Abs(nu) < 0.5 ? -nz * row * 12 : row * 12));
                sb.Append(System.FormattableString.Invariant($"<text x=\"{lx:0.#}\" y=\"{ly:0.#}\" text-anchor=\"{anchor}\" fill=\"{color(t.Ce)}\">"))
                  .Append(E($"P{t.Panel}: {N(t.Ce, "0.00")} · {N(t.Ce * t.Q, "0.00")}")).Append("</text>");
                row++;
            }
        }
        sb.Append(System.FormattableString.Invariant($"<text x=\"8\" y=\"{h + 6:0.#}\">")).Append(E("Pano: Ce médio · Ce·q (kN/m²), visto de lado; paredes paralelas ao vento ficam só na planta.")).Append("</text>");
        sb.Append(System.FormattableString.Invariant($"<text x=\"8\" y=\"{h + 20:0.#}\">")).Append(E("Panos que caem no mesmo traço (águas em fila, oitões) aparecem com os rótulos empilhados.")).Append("</text>");
        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>
    /// Como refazer à mão os coeficientes do projeto (pedido do coordenador, 26/12): de onde vem q(z), qual tabela e qual
    /// zona cada pano usa, como o Ce médio sai da área do pano, a pressão q·(Ce − Cpi) e um pano de exemplo com números.
    /// </summary>
    internal static IReadOnlyList<string> WindHowTo(StructuralModel model)
    {
        if (WindMemorialOf(model) is not { } m || m.Panels.Count == 0)
            return [];
        var (a, b) = (Math.Max(m.PlanA, m.PlanB), Math.Min(m.PlanA, m.PlanB));
        var text = new List<string>
        {
            $"Como refazer à mão. 1) Pressão dinâmica: q(z) = 0,613·Vk², com Vk = V0·S1·S2(z)·S3 = {N(m.V0, "0.#")}·{N(m.S1, "0.##")}·S2(z)·{N(m.S3, "0.##")} m/s, S2 da categoria {m.Category} e da classe {m.Class} ({m.Code}, 5.3); a tabela do perfil traz q em cada cota.",
            $"2) Geometria das tabelas: retângulo envolvente dos panos de {N(a)} × {N(b)} m (a × b), h = {N(m.Eave)} m até o topo das paredes (topo da edificação a {N(m.Height)} m), h/b = {N(m.Eave / b, "0.##")} e a/b = {N(a / b, "0.##")}. Com esses números se lê, em cada direção, a linha da Tabela 6 (paredes) e da tabela do telhado indicada na coluna \"Tabela\"; a coluna \"Zona\" diz quais zonas da tabela o pano toca.",
            "3) Ce médio: o pano recebe a média do coeficiente na sua área, ponderada pela área de cada zona e, nas paredes, por q(z) na altura; o q médio da tabela é essa média de q. Quando a coluna \"Zona\" traz um ajuste do Reação (canto reentrante, cumeeira paralela ao lado menor, túnel virtual), ele está descrito nas limitações e na ADR 0120 e é a favor da segurança em relação à tabela pura.",
            $"4) Pressão no pano: p = q médio·(Ce médio − Cpi), positiva empurrando para dentro, em cada caso de Cpi ({string.Join("; ", m.Cpi.Select(c => N(c)))}).",
        };
        // Formato 65 (ADR 0122): o pano que toca mais de uma zona leva a carga em degraus; o p médio sozinho escondia a borda
        // mais carregada e, no galpão IBLab a 90°, a troca de sinal dentro do pano (01/01/2027).
        if (Banded(model).Any())
            text.Add("5) Faixas: no pano que toca mais de uma zona, a carga não é a média, mas uma faixa por zona, com o Ce e o q dela; " +
                     "a média dessas faixas, pela área, dá o p do item 4. A tabela \"Faixas das zonas nos panos\" traz, por caso, onde cada faixa começa ao longo do eixo e a pressão nela.");
        if (m.Panels.FirstOrDefault(t => t.Kind.StartsWith("parede", StringComparison.Ordinal) && t.Ce > 0) is { } ex && m.Cpi.Count > 0)
        {
            var cpi = m.Cpi.Min();
            text.Add($"Exemplo: pano {ex.Panel} a {N(ex.Direction, "0")}°, {ex.Kind}, {ex.Source}, zona {ex.Zones}: Ce médio {N(ex.Ce, "0.###")} e q médio {N(ex.Q, "0.###")} kN/m²; com Cpi = {N(cpi)}, p = {N(ex.Q, "0.###")}·({N(ex.Ce, "0.###")} − ({N(cpi)})) = {N(ex.Q * (ex.Ce - cpi), "0.###")} kN/m² para dentro.");
        }
        return text;
    }

    internal static IEnumerable<MemorialTable> WindTrace(StructuralModel model)
    {
        if (WindMemorialOf(model) is not { } memorial)
            return [];
        return
        [
            new MemorialTable($"Perfil da pressão dinâmica ({memorial.Code}, 5.4)", ["z (m)", "S2", "Vk (m/s)", "q (kN/m²)"],
                memorial.Profile.Select(p => (IReadOnlyList<string>)[N(p.Z), N(p.S2, "0.###"), N(p.Vk, "0.##"), N(p.Q, "0.###")]).ToList()),
            new MemorialTable("Coeficientes por pano e direção", ["Direção", "Pano", "Tipo", "Tabela", "Zona", "Ce médio", "q médio (kN/m²)"],
                memorial.Panels.Select(t => (IReadOnlyList<string>)[N(t.Direction, "0") + "°", t.Panel.ToString(PtBr), t.Kind, t.Source, t.Zones,
                    N(t.Ce, "0.###"), N(t.Q, "0.###")]).ToList()),
            .. Banded(model).Any() ? [BandsTable(model)] : Array.Empty<MemorialTable>(),
        ];
    }

    // As cargas gravadas nos casos de vento (o que entrou no cálculo), não as do gerador de hoje.
    private static IEnumerable<(LoadCase Case, PanelLoad Load)> Banded(StructuralModel model) =>
        model.LoadCases.Where(c => c.WindOrigin is not null).SelectMany(c => c.PanelLoads.Where(l => l.Bands is not null).Select(l => (c, l)));

    internal static MemorialTable BandsTable(StructuralModel model) =>
        new("Faixas das zonas nos panos", ["Caso", "Pano", "Eixo", "Faixas: início (m) e pressão (kN/m²)", "Média (kN/m²)"],
            Banded(model).Select(x => (IReadOnlyList<string>)[x.Case.Name, x.Load.Panel.ToString(PtBr), Axis(x.Load.Bands!.Axis),
                string.Join("; ", x.Load.Bands!.Steps.Select(st => $"{N(st.From, "0.##")}: {N(st.Value * x.Load.Value / x.Load.Bands.Reference, "+0.000;−0.000")}")),
                N(x.Load.Value, "+0.000;−0.000")]).ToList());

    private static string Axis(Vector3 a) =>
        Math.Abs(a.X) > 0.999 ? (a.X > 0 ? "+X" : "−X") : Math.Abs(a.Y) > 0.999 ? (a.Y > 0 ? "+Y" : "−Y") : Math.Abs(a.Z) > 0.999 ? (a.Z > 0 ? "+Z" : "−Z")
        : $"({N(a.X, "0.##")}; {N(a.Y, "0.##")}; {N(a.Z, "0.##")})";
}
