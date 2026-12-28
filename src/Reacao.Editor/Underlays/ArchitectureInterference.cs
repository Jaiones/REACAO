using Reacao.Editor.Document;
using Reacao.Editor.Scene;
using Reacao.Interop.Ifc;

namespace Reacao.Editor.Underlays;

/// <summary>Tipo de interferência da estrutura com a arquitetura, do mais grave ao mais leve.</summary>
public enum InterferenceKind
{
    /// <summary>Viga dentro do vão de porta ou janela; o tamanho é quanto ela entra na altura do vão.</summary>
    BeamInOpening,

    /// <summary>Pilar dentro do vão de porta ou janela; o tamanho é quanto ele ocupa da largura do vão.</summary>
    ColumnInOpening,

    /// <summary>Viga fora das paredes com a face de baixo a menos da altura livre mínima do piso; o tamanho é a altura livre.</summary>
    LowBeam,

    /// <summary>Pilar que não toca nenhuma parede.</summary>
    ColumnOutsideWalls,

    /// <summary>Pilar que passa da face da parede; o tamanho é quanto passa.</summary>
    ColumnProud,

    /// <summary>Viga ao longo da parede que passa da face dela; o tamanho é quanto passa.</summary>
    BeamProud,
}

/// <summary>Uma interferência: a peça, o pavimento do IFC, o tamanho (m) e o ponto do modelo.</summary>
/// <param name="Name">Nome da peça na planta (P1, V101) ou o número da barra.</param>
/// <param name="Size">Medida do <see cref="InterferenceKind"/> (m); zero quando não há.</param>
public sealed record Interference(InterferenceKind Kind, int Member, string Name, string Storey, double Size, Vec3 At)
{
    /// <summary>Vão em jogo: largura e altura livres da arquitetura (m).</summary>
    public (double Width, double Height)? Opening { get; init; }
}

/// <summary>
/// Pilares e vigas do modelo contra as paredes retas, portas e janelas do IFC de arquitetura, pelas medidas das peças. Só a
/// geometria: nada muda no modelo.
/// shortcut: escadas, forros e instalações do IFC não entram; comparar com as faces de <see cref="IfcPlan.Faces"/> se pedirem.
/// </summary>
public static class ArchitectureInterference
{
    /// <summary>Folga (m) abaixo da qual a sobreposição não conta: revestimento e arredondamento do desenho.</summary>
    public const double DefaultTolerance = 0.02;

    /// <summary>Altura livre mínima de partida sob viga fora de parede (m); o usuário troca.</summary>
    public const double DefaultHeadroom = 2.3;

    /// <summary>Pavimentos do IFC a menos disto (m) um do outro são o mesmo andar: piso acabado, osso e forro costumam vir separados.</summary>
    private const double SameFloor = 1.5;

    private sealed record Wall(string Storey, Vec3 A, double Ux, double Uy, double Length, double Half, double Bottom, double Top, IReadOnlyList<IfcPlanOpening> Openings)
    {
        public (double S, double T) Local(double x, double y) => ((x - A.X) * Ux + (y - A.Y) * Uy, (y - A.Y) * Ux - (x - A.X) * Uy);

        /// <summary>Distância do ponto à parede em planta; zero dentro dela e até meia espessura além das pontas (o canto entre duas paredes).</summary>
        public double Distance(double x, double y)
        {
            var (s, t) = Local(x, y);
            return double.Hypot(Math.Max(Math.Max(-s, s - Length) - Half, 0), Math.Max(Math.Abs(t) - Half, 0));
        }
    }

    /// <summary>Peça em pé ou deitada: contorno em planta (retângulo) e cotas.</summary>
    private sealed record Piece(SceneMember Member, bool Column, Vec3[] Plan, double Bottom, double Top)
    {
        public string Name => Member.Label ?? Member.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Interferências, das portas e janelas para as saliências, e o que ficou fora da conferência.</summary>
    /// <param name="storeys">Pavimentos do IFC; nulo = todos.</param>
    /// <param name="place">Ponto do modelo de um ponto do IFC no pavimento dado; nulo = o próprio ponto.</param>
    public static (IReadOnlyList<Interference> Items, IReadOnlyList<string> Warnings) Find(ModelDocument document, IfcPlan plan,
        IReadOnlyCollection<string>? storeys = null, Func<string, Vec3, Vec3>? place = null, double tolerance = DefaultTolerance, double headroom = DefaultHeadroom)
    {
        var walls = plan.Walls.Where(w => (storeys is null || storeys.Contains(w.Storey)) && w.Length > 0.05 && w.Height > 0.05).Select(w =>
        {
            Vec3 At(double x, double y) => place is null ? new(x, y, w.Base) : place(w.Storey, new(x, y, w.Base));
            var (a, b) = (At(w.X1, w.Y1), At(w.X2, w.Y2));
            var length = double.Hypot(b.X - a.X, b.Y - a.Y);
            var scale = length / w.Length;
            return new Wall(w.Storey, a, (b.X - a.X) / length, (b.Y - a.Y) / length, length, w.Thickness * scale / 2, a.Z, a.Z + w.Height,
                w.IsPillar ? [] : [.. w.Openings.Where(o => !o.Cutout).Select(o => o with { From = o.From * scale, To = o.To * scale })]);
        }).ToList();

        var skipped = 0;
        var pieces = new List<Piece>();
        foreach (var m in SceneModel.Build(document).Members)
        {
            if (document.Members[m.Id].Section.Bounds is not { } box)
            {
                skipped++;
                continue;
            }

            var (start, end) = (m.SolidStart ?? m.Start, m.SolidEnd ?? m.End);
            var column = double.Hypot(end.X - start.X, end.Y - start.Y) < 0.02;
            if (!column && Math.Abs(end.Z - start.Z) > 0.02)
            {
                skipped++;
                continue;
            }

            Vec3 Corner(Vec3 p, double y, double z) => p + m.LocalY * y + m.LocalZ * z;
            Vec3[] section = [Corner(start, box.YMin, box.ZMin), Corner(start, box.YMax, box.ZMin), Corner(start, box.YMax, box.ZMax), Corner(start, box.YMin, box.ZMax)];
            // A viga em planta: as duas bordas da seção (y local na horizontal) ao longo do comprimento.
            pieces.Add(column ? new(m, true, section, Math.Min(start.Z, end.Z), Math.Max(start.Z, end.Z))
                : new(m, false, [section[0], section[1], section[1] + (end - start), section[0] + (end - start)], section.Min(c => c.Z), section.Max(c => c.Z)));
        }

        var items = new List<Interference>();
        foreach (var p in pieces)
            foreach (var w in walls)
                foreach (var o in w.Openings)
                    if (InOpening(p, w, o, tolerance) is { } hit)
                        items.Add(hit);

        var floors = Floors(plan, walls, place);
        for (var k = 0; k < floors.Count; k++)
        {
            var (name, z) = floors[k];
            var next = k + 1 < floors.Count ? floors[k + 1].Z : double.PositiveInfinity;
            foreach (var p in pieces)
            {
                // Paredes que a peça encontra na altura, de qualquer pavimento do IFC: o pilar ao lado delas neste andar, a viga por cima ou dentro.
                if (p.Column)
                {
                    var beside = walls.Where(w => Math.Min(Math.Min(p.Top, w.Top), next) - Math.Max(Math.Max(p.Bottom, w.Bottom), z) > 0.5).ToList();
                    if (beside.Count > 0)
                        Proud(p, beside, name);
                }
                else if (p.Top > z + 1 && p.Top <= next + 1)
                {
                    var beside = walls.Where(w => p.Top > w.Bottom + 1 && p.Bottom < w.Top + 0.35).ToList();
                    if (beside.Count > 0)
                        Beam(p, beside, name, z);
                }
            }
        }

        var warnings = new List<string>();
        if (skipped > 0)
            warnings.Add($"{skipped} barra(s) inclinada(s) ou sem medidas da seção ficaram fora da conferência.");
        var odd = plan.Lines.Where(l => l.Element is not null && l.Layer.Contains(" · IfcWall", StringComparison.OrdinalIgnoreCase)
            && (storeys is null || storeys.Any(s => l.Layer.StartsWith(IfcPlan.Layer(s, ""), StringComparison.Ordinal)))).Select(l => l.Element).Distinct()
            .Except(plan.Walls.Select(w => w.Element)).Count();
        if (odd > 0)
            warnings.Add($"{odd} parede(s) do IFC sem eixo reto (curva, em L numa peça só ou só acima do corte) ficaram fora: pilar dentro delas sai como fora das paredes.");
        return ([.. items.OrderBy(i => i.Kind).ThenBy(i => i.Storey, StringComparer.Ordinal).ThenBy(i => i.Member)], warnings);

        // Saliência: o maior afastamento, até a parede mais próxima, dos pontos do pilar em planta.
        void Proud(Piece p, List<Wall> near, string storey)
        {
            var points = Grid(p.Plan, 9, 9).ToList();
            var center = Center(p);
            var gaps = points.Select(q => near.Min(w => w.Distance(q.X, q.Y))).ToList();
            if (gaps.Min() > tolerance)
                items.Add(new(InterferenceKind.ColumnOutsideWalls, p.Member.Id, p.Name, storey, 0, center));
            else if (gaps.Max() > tolerance)
                items.Add(new(InterferenceKind.ColumnProud, p.Member.Id, p.Name, storey, gaps.Max(), center));
        }

        void Beam(Piece p, List<Wall> near, string storey, double floor)
        {
            var steps = Math.Max((int)Math.Ceiling((p.Member.End - p.Member.Start).Length / 0.1), 2);
            var (length, free, proud) = ((p.Plan[3] - p.Plan[0]).Length, 0, 0.0);
            Vec3? at = null, side = null;
            foreach (var slice in Grid(p.Plan, 2, steps + 1).Chunk(2))
            {
                var mid = (slice[0] + slice[1]) * 0.5;
                // Só as paredes ao longo da viga: a que cruza não a esconde.
                var along = near.Where(w => w.Distance(mid.X, mid.Y) <= tolerance && Math.Abs(w.Ux * (p.Plan[3].Y - p.Plan[0].Y) - w.Uy * (p.Plan[3].X - p.Plan[0].X)) < 0.05 * length).ToList();
                if (near.All(w => w.Distance(mid.X, mid.Y) > tolerance))
                {
                    free++;
                    at ??= mid;
                }
                else if (along.Count > 0 && slice.Max(q => along.Min(w => w.Distance(q.X, q.Y))) is var out_ && out_ > Math.Max(tolerance, proud + 1e-9))
                {
                    (proud, side) = (out_, mid);
                }
            }

            if (p.Bottom - floor < headroom && free * length / (steps + 1) > 0.3)
                items.Add(new(InterferenceKind.LowBeam, p.Member.Id, p.Name, storey, p.Bottom - floor, at!.Value));
            if (side is { } s)
                items.Add(new(InterferenceKind.BeamProud, p.Member.Id, p.Name, storey, proud, s));
        }
    }

    /// <summary>Andares do IFC, de baixo para cima: nome e cota do pavimento com mais área de parede de cada grupo de pavimentos próximos.</summary>
    private static List<(string Name, double Z)> Floors(IfcPlan plan, List<Wall> walls, Func<string, Vec3, Vec3>? place)
    {
        var floors = new List<(string Name, double Z, double Area, double First)>();
        foreach (var s in walls.GroupBy(w => w.Storey).Select(g => (Name: g.Key, Area: g.Sum(w => w.Length * (w.Top - w.Bottom)),
            Z: plan.Storeys.FirstOrDefault(s => s.Name == g.Key) is { } st ? place?.Invoke(st.Name, new(0, 0, st.Elevation)).Z ?? st.Elevation : g.Min(w => w.Bottom))).OrderBy(s => s.Z))
        {
            if (floors.Count > 0 && s.Z - floors[^1].First < SameFloor)
            {
                if (s.Area > floors[^1].Area)
                    floors[^1] = (s.Name, s.Z, s.Area, floors[^1].First);
            }
            else
            {
                floors.Add((s.Name, s.Z, s.Area, s.Z));
            }
        }

        return [.. floors.Select(f => (f.Name, f.Z))];
    }

    private static Interference? InOpening(Piece p, Wall w, IfcPlanOpening o, double tolerance)
    {
        var height = Math.Min(p.Top, w.Bottom + o.Top) - Math.Max(p.Bottom, w.Bottom + o.Bottom);
        if (height <= tolerance)
            return null;
        // Contorno da peça em planta recortado pelo vão, nas coordenadas da parede.
        List<(double S, double T)> shape = [.. p.Plan.Select(c => w.Local(c.X, c.Y))];
        shape = Clip(Clip(Clip(Clip(shape, q => q.S - o.From), q => o.To - q.S), q => q.T + w.Half), q => w.Half - q.T);
        if (shape.Count < 3)
            return null;
        var width = shape.Max(q => q.S) - shape.Min(q => q.S);
        if (width <= tolerance || shape.Max(q => q.T) - shape.Min(q => q.T) <= tolerance)
            return null;
        var (s, t) = (shape.Average(q => q.S), shape.Average(q => q.T));
        return new(p.Column ? InterferenceKind.ColumnInOpening : InterferenceKind.BeamInOpening, p.Member.Id, p.Name, w.Storey, p.Column ? width : height,
            new(w.A.X + w.Ux * s - w.Uy * t, w.A.Y + w.Uy * s + w.Ux * t, Math.Max(p.Bottom, w.Bottom + o.Bottom)))
        {
            Opening = (o.To - o.From, o.Top - o.Bottom),
        };
    }

    /// <summary>Parte do polígono convexo onde <paramref name="side"/> é positivo.</summary>
    private static List<(double S, double T)> Clip(List<(double S, double T)> shape, Func<(double S, double T), double> side)
    {
        var kept = new List<(double S, double T)>();
        for (var i = 0; i < shape.Count; i++)
        {
            var (a, b) = (shape[i], shape[(i + 1) % shape.Count]);
            var (da, db) = (side(a), side(b));
            if (da >= 0)
                kept.Add(a);
            if (da * db < 0)
                kept.Add((a.S + (b.S - a.S) * da / (da - db), a.T + (b.T - a.T) * da / (da - db)));
        }

        return kept;
    }

    /// <summary>Pontos do retângulo em planta: <paramref name="across"/> por fila, de borda a borda.</summary>
    private static IEnumerable<Vec3> Grid(Vec3[] plan, int across, int along)
    {
        for (var j = 0; j < along; j++)
            for (var i = 0; i < across; i++)
                yield return plan[0] + (plan[1] - plan[0]) * ((double)i / (across - 1)) + (plan[3] - plan[0]) * ((double)j / (along - 1));
    }

    private static Vec3 Center(Piece p) => (p.Plan[0] + p.Plan[2]) * 0.5;
}
