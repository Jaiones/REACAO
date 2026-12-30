using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Lista de ferros da parede de concreto, com a malha das duas faces em toda a altura e largura. N1 e N2 são as verticais da frente e do
    /// verso, N3 e N4 as horizontais, N5 e N6 as esperas do pé, N7 o reforço das aberturas e N8 os grampos. Contorno e aberturas podem ter qualquer forma.
    /// <list type="bullet">
    /// <item>Ponta livre ou em abertura: dobra que atravessa a espessura. Ponta em laje, viga, pilar ou outra parede: dobra de ℓb (9.4.2.4).</item>
    /// <item>Parede que continua no mesmo plano: a barra passa ℓ0t para dentro da vizinha, uma vez só.</item>
    /// <item>Pé sem parede embaixo: espera com ℓb no apoio e ℓ0t emendado (Tabela 9.4, α0t = 2, todas na mesma seção).</item>
    /// <item>Abertura: metade das barras cortadas de cada lado, ao menos duas por face, com ℓb além dos cantos.</item>
    /// <item>Parede comprimida: grampos entre as faces contra a flambagem das verticais (18.2.4), de <see cref="WallTies"/>.</item>
    /// </list>
    /// </summary>
    /// <param name="layers">Vertical da frente, vertical do verso, horizontal da frente e do verso; com alguma nula, a lista sai vazia.</param>
    /// <param name="tied">Parede comprimida, com grampos; as verticais das duas faces têm o mesmo espaçamento.</param>
    public static IReadOnlyList<BarMark> WallSchedule(StructuralModel model, Plate plate, IReadOnlyList<SlabLayer?> layers, double cover, bool tied = false)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Count != 4 || layers.Any(l => l is null) || Fck(plate.Material) is not { } fck)
            return [];
        var concrete = new ConcreteDesignParameters(fck);
        var stock = ConcreteCriteria.ForWalls(model).StockLength;
        var normal = PlaneGeometry.Normal(plate.Outline);
        var across = Vector3.Cross(new(0, 0, 1), normal).Normalized();
        var up = Vector3.Cross(normal, across);
        var origin = plate.Outline[0];
        (double X, double Y) Local(Vector3 p) => (Vector3.Dot(p - origin, across), Vector3.Dot(p - origin, up));
        var outline = plate.Outline.Select(Local).ToList();
        var openings = (plate.Openings ?? []).Select(o => o.Select(Local).ToList()).ToList();
        var (x0, x1, y0, y1) = (outline.Min(p => p.X), outline.Max(p => p.X), outline.Min(p => p.Y), outline.Max(p => p.Y));
        var turn = Math.Max(plate.Thickness - 2 * cover, 0);
        var bars = new List<(int Position, double Diameter, double Length, int Count)>();

        var ties = tied ? WallTies(plate.Thickness, layers) : default;
        for (var i = 0; i < 4; i++)
        {
            var layer = layers[i]!;
            var vertical = i < 2;
            var lb = WallAnchorage(layer.Diameter, vertical);
            var (from, to) = vertical ? (x0, x1) : (y0, y1);
            var edge = cover + layer.Diameter / 2;
            var gaps = Math.Max((int)Math.Ceiling((to - from - 2 * edge) / layer.Spacing - 1e-9), 1);
            for (var k = 0; k <= gaps; k++)
            {
                var at = from + edge + (to - from - 2 * edge) * k / gaps;
                foreach (var (a, b) in Runs(vertical, at))
                {
                    var length = b.At - a.At;
                    foreach (var (end, sign) in new[] { (a, -1), (b, 1) })
                    {
                        var p = origin + (vertical ? across * at + up * end.At : across * end.At + up * at);
                        var kind = end.Opening ? WallEnd.Free : EndAt(model, plate, normal, p, (vertical ? up : across) * sign);
                        var foot = vertical && sign < 0 && !end.Opening;
                        length += kind == WallEnd.Continues ? (sign > 0 ? 2 * lb : 0) : foot ? -cover : kind == WallEnd.Held ? lb : turn - cover;
                        if (foot && kind != WallEnd.Continues)
                            Add(4 + i, layer.Diameter, 3 * lb, 1);
                    }

                    Add(i, layer.Diameter, length, 1, 2 * lb);
                    // Cada grampo segura "Held" barras de cada lado; a última barra ganha o seu se o grupo da ponta ficou sem nenhum.
                    if (tied && i == 0 && (k % ties.Every == ties.Every / 2 || k == gaps && gaps % ties.Every < ties.Every / 2))
                        Add(7, ties.Diameter, plate.Thickness - 2 * cover - ties.Diameter + 2 * Math.Max(5 * ties.Diameter, 0.05), (int)Math.Ceiling((b.At - a.At) / ties.Spacing - 1e-9));
                }
            }

            foreach (var o in openings)
            {
                var (ox0, ox1, oy0, oy1) = (o.Min(p => p.X), o.Max(p => p.X), o.Min(p => p.Y), o.Max(p => p.Y));
                var (along, cut, full) = vertical ? (oy1 - oy0, ox1 - ox0, y1 - y0) : (ox1 - ox0, oy1 - oy0, x1 - x0);
                var sides = vertical ? (ox0 > x0 + 0.01 ? 1 : 0) + (ox1 < x1 - 0.01 ? 1 : 0) : (oy0 > y0 + 0.01 ? 1 : 0) + (oy1 < y1 - 0.01 ? 1 : 0);
                Add(6, layer.Diameter, Math.Min(along + 2 * lb, full - 2 * cover), sides * Math.Max(2, (int)Math.Ceiling(cut / layer.Spacing / 2 - 1e-9)), 2 * lb);
            }
        }

        return [.. bars.GroupBy(b => (b.Position, b.Diameter, b.Length)).OrderBy(g => g.Key.Position).ThenByDescending(g => g.Key.Length).GroupBy(g => g.Key.Position)
            .SelectMany(p => p.Select((g, i) => new BarMark($"N{p.Key + 1}{(i > 0 ? $"-{i + 1}" : "")}", g.Key.Diameter, g.Sum(b => b.Count), g.Key.Length)))];

        // Horizontal da parede fica longe do fundo da concretagem: má aderência (9.3.2.1).
        double WallAnchorage(double diameter, bool vertical) => Anchorage.Basic(diameter, concrete, goodBond: vertical);

        // Comprimento para cima ao centímetro; acima da barra comercial, em pedaços iguais emendados.
        void Add(int position, double diameter, double length, int count, double lap = 0)
        {
            if (length <= 0 || count == 0)
                return;
            var pieces = length <= stock + 1e-9 ? 1 : (int)Math.Ceiling((length - lap) / (stock - lap) - 1e-9);
            bars.Add((position, diameter, Math.Ceiling((length + (pieces - 1) * lap) / pieces * 100 - 1e-6) / 100, count * pieces));
        }

        // Trechos de concreto na reta "at", pelos cruzamentos com o contorno e as aberturas.
        IEnumerable<((double At, bool Opening) From, (double At, bool Opening) To)> Runs(bool vertical, double at)
        {
            var cuts = new List<(double At, bool Opening)>();
            foreach (var (polygon, opening) in openings.Select(o => (o, true)).Prepend((outline, false)))
                for (var i = 0; i < polygon.Count; i++)
                {
                    var (p, q) = (polygon[i], polygon[(i + 1) % polygon.Count]);
                    var ((s, a), (t, b)) = vertical ? (p, q) : ((p.Y, p.X), (q.Y, q.X));
                    if (s > at != t > at)
                        cuts.Add((a + (b - a) * (at - s) / (t - s), opening));
                }

            cuts.Sort((a, b) => a.At.CompareTo(b.At));
            for (var i = 0; i + 1 < cuts.Count; i += 2)
                if (cuts[i + 1].At - cuts[i].At > 0.05)
                    yield return (cuts[i], cuts[i + 1]);
        }
    }

    /// <summary>
    /// Grampos da parede comprimida: retos, através da espessura, com gancho de 135° na vertical de cada face. Cada um protege as barras a
    /// até 20φt dele, no máximo duas de cada lado (18.2.4); na altura, 20 cm, a espessura e 12φ da vertical, com φt ≥ 5 mm e φ/4 (18.4.3).
    /// Entre 5, 6,3 e 8 mm, a bitola de menor massa, sem passar da horizontal, por causa do cobrimento.
    /// </summary>
    /// <returns>φt, um grampo a cada quantas verticais e o espaçamento na altura (m).</returns>
    public static (double Diameter, int Every, double Spacing) WallTies(double thickness, IReadOnlyList<SlabLayer?> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var (thin, thick) = (Math.Min(layers[0]!.Diameter, layers[1]!.Diameter), Math.Max(layers[0]!.Diameter, layers[1]!.Diameter));
        var spacing = Math.Floor(Math.Min(Math.Min(0.20, thickness), 12 * thin) * 100 + 1e-6) / 100;
        var outer = Math.Max(Math.Min(layers[2]!.Diameter, layers[3]!.Diameter), 0.005);
        return new[] { 0.005, 0.0063, 0.008 }.Where(t => t >= thick / 4 - 1e-9 && t <= outer + 1e-9).DefaultIfEmpty(Math.Max(outer, thick / 4))
            .Select(t => (t, 1 + 2 * Math.Min(2, (int)Math.Floor(20 * t / layers[0]!.Spacing + 1e-9)), spacing)).MinBy(x => x.t * x.t / x.Item2);
    }

    private enum WallEnd { Free, Held, Continues }

    private static WallEnd EndAt(StructuralModel model, Plate wall, Vector3 normal, Vector3 end, Vector3 outward)
    {
        var others = model.Plates.Where(p => p.Id != wall.Id && IsConcrete(p.Material)).Select(p => (Plate: p, Flat: Math.Abs(Vector3.Dot(PlaneGeometry.Normal(p.Outline), normal)) > 0.999)).ToList();
        if (others.Any(o => o.Flat && Holds(o.Plate, end + outward * 0.05)))
            return WallEnd.Continues;
        return others.Any(o => !o.Flat && Holds(o.Plate, end)) || model.Members.Any(m => IsConcrete(m.Material) && Distance(end, new(m.Start.X, m.Start.Y, m.Start.Z), new(m.End.X, m.End.Y, m.End.Z)) < 0.02)
            ? WallEnd.Held : WallEnd.Free;

        static double Distance(Vector3 p, Vector3 a, Vector3 b)
        {
            var axis = b - a;
            return (p - a - axis * Math.Clamp(Vector3.Dot(p - a, axis) / Vector3.Dot(axis, axis), 0, 1)).Length;
        }

        // O ponto está na placa, com 2 cm de folga no plano e na borda.
        static bool Holds(Plate plate, Vector3 p)
        {
            var o = plate.Outline;
            var n = PlaneGeometry.Normal(o);
            if (Math.Abs(Vector3.Dot(p - o[0], n)) > 0.02)
                return false;
            var x = (o[1] - o[0]).Normalized();
            var y = Vector3.Cross(n, x);
            (double X, double Y) At(Vector3 v) => (Vector3.Dot(v - o[0], x), Vector3.Dot(v - o[0], y));
            var (inside, c) = (false, At(p));
            for (var i = 0; i < o.Count; i++)
            {
                var (from, to) = (o[i], o[(i + 1) % o.Count]);
                if (Distance(p, from, to) < 0.02)
                    return true;
                var (a, b) = (At(from), At(to));
                if (a.Y > c.Y != b.Y > c.Y && c.X < a.X + (b.X - a.X) * (c.Y - a.Y) / (b.Y - a.Y))
                    inside = !inside;
            }

            return inside;
        }
    }
}
