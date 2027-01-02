using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>
    /// Menor sapata de divisa (com a viga alavanca) ou associada que atende, do zero e com lados de 5 em 5 cm, a partir de 60 cm. Para cada comprimento na linha
    /// dos pilares, a largura cresce até o solo passar e a altura, da menor rígida (22.6.1), até o resto passar com barras a pelo menos 10 cm; fica o menor volume de concreto.
    /// A de divisa mantém a folga gravada, com a largura entre 1 e 3 vezes o comprimento, e a viga parte do lado do pilar mais 5 cm e da altura da
    /// sapata. A associada fica centrada na resultante de serviço e cobre os dois pilares com 10 cm. Malhas gravadas mantêm φ e espaçamento, com
    /// mais barras, ou bitola maior, onde o tirante pede; as da viga, as de cima e os estribos são refeitos. Nada é gravado; sem solução até <paramref name="maxSide"/>, volta a última
    /// tentativa, que não atende.
    /// </summary>
    public static FootingResize ResizePair(Foundation f, Func<int, IReadOnlyList<FoundationLoad>> loadsAt, Func<int, (double X, double Y)> nodeXY,
        ConcreteCriteria? criteria = null, bool seismic = false, (double Height, bool PlateBuried) pedestal = default, double starters = 0, double maxSide = 8)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(loadsAt);
        ArgumentNullException.ThrowIfNull(nodeXY);
        var edge = f.Kind == FoundationKind.EdgeFooting;
        if (!edge && f.Kind != FoundationKind.CombinedFooting)
            throw new ArgumentException("Só sapata de divisa ou associada.");
        var office = criteria ?? ConcreteCriteria.Default;
        var cover = Math.Max(f.Cover, Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, office.Exposure, office.RigorousControl));
        var (first, other) = (f.Columns[0], edge ? f.LeverNode!.Value : f.Columns[1].Node);
        var (p1, p2) = (nodeXY(first.Node), nodeXY(other));
        var (dx, dy) = (p2.X - p1.X, p2.Y - p1.Y);
        var span = Math.Sqrt(dx * dx + dy * dy);
        MemberCheckResult Verify(Foundation g) => Check(g, loadsAt, nodeXY, criteria, seismic: seismic, pedestal: pedestal);
        var service = loadsAt(first.Node).Where(l => !l.Ultimate).ToList();
        if (!(span > 0) || service.Count == 0 || !(service.Max(l => l.N) > 0) || f.SoilPressure is not { } soil)
            return new(f, f, Verify(f));

        var (ux, uy, cos, sin) = (dx / span, dy / span, Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var alongA = Math.Abs(ux * cos + uy * sin) >= Math.Abs(-ux * sin + uy * cos);
        (double Along, double Across) Sides(FoundationColumn c) => alongA ? (c.Ap, c.Bp) : (c.Bp, c.Ap);
        var side = Sides(first);
        // O retângulo equivalente do L, T ou U na direção transversal, a dos tirantes.
        double Across(FoundationColumn c) => c.Equal is { } q ? (alongA ? q.Bp : q.Ap) : Sides(c).Across;
        double Cross(FoundationColumn c) => c.Ends(!alongA) is var ends ? 2 * Math.Max(-ends.From, ends.To) : 0;
        var n1 = service.Max(l => l.N);
        double rim = 0, start, end, center = 0, area;
        if (edge)
        {
            rim = Math.Max((alongA ? f.A : f.B) / 2 - Math.Sqrt(f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY), OuterReach(f, first));
            area = n1 / soil;
            (start, end) = (Math.Max(rim + OuterReach(f, first, inner: true) + 0.10, Math.Sqrt(area / 3)), Math.Min(Math.Sqrt(1.5 * area) + 0.30, Math.Min(span, maxSide)));
        }
        else
        {
            // Resultante das maiores reações de serviço dos dois pilares, como a janela posiciona a associada.
            var (a, b) = (n1, loadsAt(other).Where(l => !l.Ultimate).Select(l => l.N).DefaultIfEmpty(0).Max());
            center = a + b > 0 ? Math.Clamp(b * span / (a + b), 0, span) : span / 2;
            area = Math.Max(a + b, 0) / soil;
            double Far(FoundationColumn c, bool forward) => ((alongA ? ux * cos + uy * sin : uy * cos - ux * sin) > 0) == forward ? c.Ends(alongA).To : -c.Ends(alongA).From;
            var ends = (First: center + Far(first, false), Second: span - center + Far(f.Columns[1], true));
            start = 2 * (Math.Max(ends.First, ends.Second) + 0.10);
            end = Math.Min(1.4 * start, maxSide);
        }

        var across = edge ? Cross(first) : Math.Max(Cross(first), Cross(f.Columns[1]));
        (Foundation Footing, MemberCheckResult Check, double Volume)? best = null, last = null;
        start = Side(Up(Math.Max(start, MinimumSide)), office);
        for (var length = start; length <= Math.Max(end, start) + 1e-9; length = Side(Up(length + 0.05), office))
        {
            var width = Side(Up(Math.Max(area / length, new[] { across + 0.10, edge ? length : 0, MinimumSide }.Max())), office);
            var h = Lowest(width);
            for (var i = 0; i < 60 && width <= maxSide + 1e-9 && h <= 2.5; i++)
            {
                if (edge && width > 3 * length + 1e-9)
                    break;
                var volume = length * width * h;
                if (best is { } found && volume >= found.Volume)
                    break; // só cresce daqui em diante
                var g = Place(length, width, h);
                var check = Verify(g);
                if (last is null)
                    last = (g, check, volume);
                // Solo, deslizamento (peso do aterro) e lado mínimo pedem base maior; o resto, altura (a da viga tem a busca dela).
                if (check.Checks.Any(c => c.Id is "SOLO" or "DESLIZAMENTO" or "DIMENSAO_MINIMA" && c.Utilization > 1))
                {
                    width = Side(Math.Round(width + 0.05, 6), office);
                    h = Math.Max(h, Lowest(width));
                    continue;
                }

                if (Dense(check, length, width) || check.Checks.Any(c => c.Id is not ("ARMADURA_ADOTADA" or "VIGA_ALAVANCA_SECAO" or "VIGA_ALAVANCA_BARRAS" or "VIGA_ALAVANCA_FLECHA") && !(c.Utilization <= 1)))
                {
                    h = Math.Round(h + 0.05, 6);
                    continue;
                }

                if (edge)
                {
                    if (WithLever(g) is not { } full)
                        break;
                    var beam = full.LeverBeam!;
                    volume += beam.Width * (beam.Height * Math.Max(span - length, 0) + Math.Max(beam.Height - h, 0) * length);
                    (g, check) = (full, Verify(full));
                    // O peso da viga final pode passar o solo do limite.
                    if (check.Checks.Any(c => c.Id == "SOLO" && c.Utilization > 1))
                    {
                        width = Side(Math.Round(width + 0.05, 6), office);
                        h = Math.Max(h, Lowest(width));
                        continue;
                    }
                }

                else
                {
                    // As barras de cima e os estribos entram na altura útil.
                    if (WithTop(g, check) is not { } full || (check = Verify(full)).Checks.Any(c => c.Id != "ARMADURA_ADOTADA" && !(c.Utilization <= 1 + 1e-9)))
                    {
                        h = Math.Round(h + 0.05, 6);
                        continue;
                    }

                    g = full;
                }

                if (best is null || volume < best.Value.Volume)
                    best = (g, check, volume);
                break;
            }
        }

        var (after, result, _) = best ?? last ?? (f, Verify(f), 0);
        // A malha gravada que não cobre os tirantes ganha barras do mesmo φ.
        for (var i = 0; i < 3 && after.Bars is { Count: > 0 } laid && result.Checks.Any(c => !(c.Utilization <= 1 + 1e-9)); i++)
        {
            List<FoundationBars> more = [.. laid.Select(bar =>
            {
                var position = bar.Position.Trim().ToLowerInvariant();
                var need = position is "a" or "b" ? result.Checks.SelectMany(c => c.Trail.Symbols).Where(s => s.Name == "As," + position && double.IsFinite(s.Value)).Select(s => s.Value / 1e4).DefaultIfEmpty(0).Max() : 0;
                var have = laid.Where(x => x.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase)).Sum(x => x.Count * Area(x.Diameter));
                if (need <= have)
                    return bar;
                // Mais barras do mesmo φ até 10 cm de passo; daí em diante, φ maior.
                var free = (position == "a" ? after.B : after.A) - 2 * cover;
                var (phi, count) = office.FootingBarDiameters.Where(p => p >= bar.Diameter - 1e-9)
                    .Select(p => (Phi: p, N: Math.Max((int)Math.Ceiling(bar.Count * need / have * Area(bar.Diameter) / Area(p) - 1e-9), (int)Math.Ceiling(free / 0.20 - 1e-9) + 1)))
                    .FirstOrDefault(x => free / (x.N - 1) >= 0.10 - 1e-9, (Phi: bar.Diameter, N: (int)Math.Ceiling(bar.Count * need / have - 1e-9)));
                return bar with { Diameter = phi, Count = count, Spacing = bar.Spacing is null || count < 2 ? bar.Spacing : Math.Floor(free / (count - 1) * 100) / 100 };
            })];
            if (more.SequenceEqual(laid))
                break;
            (after, result) = (after with { Bars = more }, Verify(after with { Bars = more }));
            // A bitola nova da malha muda a altura útil da associada.
            if (!edge && WithTop(after, result) is { } again)
                (after, result) = (again, Verify(again));
        }

        return new(f, after, result);

        // Altura baixa que só fecha com barras a menos de 10 cm (da bitola gravada, ou φ 16 se for mais fina).
        bool Dense(MemberCheckResult check, double length, double width)
        {
            double Most(params string[] names) => check.Checks.SelectMany(c => c.Trail.Symbols).Where(s => names.Contains(s.Name) && double.IsFinite(s.Value)).Select(s => s.Value).DefaultIfEmpty(0).Max();
            double Fits(string position) => Area(f.Bars?.Where(b => b.Position.Trim() == position).Select(b => b.Diameter).Append(0.016).Max() ?? 0.016) / 0.10 * 1e4;
            var (main, cross) = alongA ? ("a", "b") : ("b", "a");
            return Most("As," + main, "As,sup") > Fits(main) * width || Most("As," + cross) > Fits(cross) * length;
        }

        Foundation? WithTop(Foundation g, MemberCheckResult check) => CombinedBars(g, check, office.Aggregate, office.FootingBarDiameters) is { Count: > 0 } bars
            ? g with { Bars = [.. (g.Bars ?? []).Where(b => !CombinedPositions.IsCombined(b)), .. bars] } : null;

        double Lowest(double width)
        {
            var h = Math.Max(MinimumHeight, office.FootingMinHeight);
            while (h < cover + starters - 1e-9 || h < (width - (edge ? Across(first) : Math.Min(Across(first), Across(f.Columns[1])))) / 3 - 1e-9)
                h = Math.Round(h + 0.05, 6);
            return h;
        }

        Foundation Place(double length, double width, double h)
        {
            var e = edge ? length / 2 - rim : center;
            var (a, b) = alongA ? (length, width) : (width, length);
            return f with
            {
                A = a, B = b, H = h, Cover = cover, OffsetX = e * ux, OffsetY = e * uy, Bars = Rebar(f with { Cover = cover }, a, b, fewer: true),
                LeverBeam = edge ? new(Up(side.Across + 0.05), h) : null,
            };
        }

        // Viga alavanca: a altura sobe de 5 em 5 cm até duas vezes e meia a da sapata, e depois a largura.
        Foundation? WithLever(Foundation g)
        {
            for (var bw = g.LeverBeam!.Width; bw <= Math.Max(g.LeverBeam.Width, side.Across) + 0.31; bw = Math.Round(bw + 0.05, 6))
            {
                for (var hv = g.H; hv <= Math.Max(2.5 * g.H, 1.0) + 1e-9; hv = Math.Round(hv + 0.05, 6))
                {
                    var tried = g with { LeverBeam = new(bw, hv) };
                    var check = Verify(tried);
                    if (check.Checks.FirstOrDefault(c => c.Id == "VIGA_ALAVANCA_SECAO") is not { } section)
                        return null;
                    if (section.Utilization > 1 || LeverBars(tried, check, office.Aggregate, office.FootingBarDiameters) is not { Count: > 0 } bars)
                        continue;
                    var full = tried with { Bars = [.. tried.Bars ?? [], .. bars] };
                    if (Verify(full).Checks.All(c => c.Id is not ("VIGA_ALAVANCA_BARRAS" or "VIGA_ALAVANCA_FLECHA") || c.Utilization <= 1 + 1e-9))
                        return full;
                }
            }

            return null;
        }
    }
}
