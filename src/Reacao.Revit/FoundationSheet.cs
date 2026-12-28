using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Sapata ou bloco já armado (ADR 0180, 10.1f), no arranjo das pranchas do João, em 1:25; <see cref="PieceSheets"/> põe várias na mesma folha. Sapata: planta com as
/// barras destacadas embaixo e à direita dela, e um corte com as esperas. Bloco: planta, corte A-A e corte B-B lado a lado, com
/// as barras de cima acima do corte e as de baixo, abaixo.
/// </summary>
public static class FoundationSheet
{
    /// <summary>Papel (mm) entre uma barra destacada e a seguinte, com a etiqueta e os ganchos.</summary>
    private const double Row = 21;

    /// <summary>Papel (mm) entre um corte e o título do que vai embaixo dele.</summary>
    private const double Under = 35;

    /// <summary>Número gravado na fundação pelo Reação; nulo se o elemento não é fundação ou não veio dele.</summary>
    internal static int? NumberOf(Element element) => ModelReader.IsFoundation(element) && (element is Floor || element is FamilyInstance f && ModelReader.IsPyramid(f.Symbol)) ? BarNumbers.Of(element)
        : ModelReader.IsPedestal(element) ? -BarNumbers.Of(element) : null;

    /// <summary>Cria a folha da fundação; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int foundation, string number, string titleBlock = "") =>
        PieceSheets.CreateOne(doc, Kind(), foundation, number, titleBlock);

    internal static PieceSheets.Kind Kind() => new("F", "A fundação", "da fundação", "das fundações",
        (sheet, area, assembly, foundation, host, rebars, warnings) => Draw(host.Document, sheet, area, assembly, foundation, host, rebars, warnings))
    {
        Find = ModelReader.Foundation,
        Named = NameOf,
        With = (doc, foundation) => ModelReader.Piles(doc, foundation).Select(p => p.Id),
        Axes = AxesOf,
    };

    /// <summary>S5 na sapata e B5 no bloco.</summary>
    /// <summary>
    /// O Revit deita a barra de pé sempre com o alto à esquerda do +X ou do +Y, para onde quer que ela dobre: só a que corre no sentido negativo fica com o gancho
    /// embaixo quando a corrida vira para a esquerda da folha. As esperas dobram para os dois lados, e serve qualquer uma da posição.
    /// </summary>
    private static Rebar Upright(IEnumerable<Rebar> mark) => mark.FirstOrDefault(r => Axis(r) is var axis && axis[^1] - axis[0] is var runs
        && (Math.Abs(runs.X) > Math.Abs(runs.Y) ? runs.X : runs.Y) < -1e-6) ?? mark.First();

    internal static string NameOf(Document doc, int foundation) => $"{(ModelReader.Piles(doc, foundation).Count > 0 ? "B" : "S")}{foundation}";

    /// <summary>Eixos da fundação, com o x na direção a. O Revit reordena os lados do contorno; as barras de baixo são sempre as da direção a.</summary>
    internal static Transform AxesOf(Document doc, Element footing)
    {
        var axes = Transform.Identity;
        var lowest = RebarWriter.Existing(doc, [footing.Id]).Select(doc.GetElement).Cast<Rebar>()
            .Where(r => !IsTransverse(r) && !Parallel(r, XYZ.BasisZ)).MinBy(Height);
        if (lowest is not null)
            axes.BasisX = (Longest(lowest).GetEndPoint(1) - Longest(lowest).GetEndPoint(0)).Normalize();
        (axes.BasisY, axes.Origin) = (XYZ.BasisZ.CrossProduct(axes.BasisX), Middle(Corners(footing)));
        return axes;
    }

    private static void Draw(Document doc, ViewSheet sheet, RevitSheetArea area, ElementId assembly, int foundation, Element host, List<Rebar> rebars, List<string> warnings)
    {
        const double Left = 35, Between = 60, Margin = 24, Top = 60;
        var a = AxesOf(doc, host).BasisX;
        var b = XYZ.BasisZ.CrossProduct(a);
        var corners = Corners(host);
        var middle = Middle(corners);
        var loops = rebars.Where(IsTransverse).ToList();
        var straight = rebars.Except(loops).ToList();
        // A direção da barra é a do trecho mais comprido; a espera é a que sobe.
        var (alongA, alongB) = (straight.Where(r => Parallel(r, a)).ToList(), straight.Where(r => Parallel(r, b)).ToList());
        var starters = straight.Where(r => Parallel(r, XYZ.BasisZ)).ToList();
        var pedestal = ModelReader.Pedestal(doc, foundation);
        var stub = pedestal is null ? [] : Corners(pedestal);
        var ends = starters.SelectMany(r => Axis(r)).Concat(stub).ToList();
        var (sizeA, sizeB, depth) = (Extent(corners, a), Extent(corners, b), Extent(corners, XYZ.BasisZ));
        var rise = Math.Max(0, ends.Select(p => p.Z).DefaultIfEmpty(0).Max() - corners.Max(p => p.Z));
        // Deitados: os do arranque do pilar e os laterais do bloco; de pé, os que cruzam o tirante.
        var level = loops.Where(r => Extent(Axis(r), XYZ.BasisZ) < 0.01).ToList();
        var upright = loops.Except(level).ToList();
        var cap = upright.Count > 0 || ModelReader.Piles(doc, foundation).Count > 0;

        // O que cada escala ocupa, com a mesma conta do desenho mais abaixo: a planta com as barras destacadas, e os cortes ao lado dela.
        (double Right, double Foot) Taken(int scale, bool stacked)
        {
            double On(double feet) => Millimeters(feet) / scale;
            var (bottom, beside) = (On(sizeB) + (cap ? 22 : 14), On(sizeA) + (cap ? 28 : 14) + (Row + 6) * (Marks(cap ? [] : alongB).Count + Marks(starters).Count));
            foreach (var mark in Marks(cap ? [] : alongA).Concat(Marks(level)))
                bottom += (IsTransverse(mark.First()) ? On(Extent(Axis(mark.First()), b)) : 0) + Row;
            var (start, end, line) = (Left + beside + 25, 0.0, area.Height - Top);
            var foot = line - bottom;
            foreach (var (size, bars, first) in cap ? [(sizeA, alongA, true), (sizeB, [.. alongB, .. upright], false)] : new[] { (sizeA, new List<Rebar>(), true) })
            {
                var (over, under) = Heights(On, bars, first && upright.Count > 0);
                (var low, end) = (line - Math.Max(0, over - On(depth) / 2 - 10) - On(depth) / 2 - under, Math.Max(end, start + 20 + On(size) + 30));
                foot = Math.Min(foot, low);
                if (stacked)
                    line = low - Under;
                else
                    start += 20 + On(size) + Between;
            }

            return (end, foot);
        }

        // Papel (mm) acima e abaixo do meio do corte, com as barras destacadas nele.
        (double Over, double Under) Heights(Func<double, double> on, List<Rebar> bars, bool zone)
        {
            var (over, under) = (on(depth) / 2 + on(rise) + (zone ? 24 : 10), on(depth) / 2 + (cap ? 12 : 18));
            foreach (var mark in Marks(bars))
            {
                var tall = on(Extent(Axis(mark.First()), XYZ.BasisZ));
                (over, under) = Above(mark) ? (over + tall + Row, under) : (over, under + tall + Row);
            }

            return (over, under);
        }

        bool Above(IGrouping<string, Rebar> mark) => Height(mark.First()) > middle.Z && !upright.Contains(mark.First());

        // Na maior escala que couber; no bloco, com o corte B-B ao lado do A-A ou, se faltar largura, embaixo dele.
        int[] scales = [25, 50, 75, 100];
        var options = from s in scales from under in cap ? new[] { false, true } : [false] select (Scale: s, Stacked: under);
        var (scale, stacked) = options.Where(o => Taken(o.Scale, o.Stacked) is var (right, low) && right <= area.Width && low >= 0)
            .DefaultIfEmpty((scales[^1], false)).First();
        var name = $"Fundação {foundation}";
        View Facing(string title, IEnumerable<XYZ> crop, double margin, Func<View, bool> fits, params AssemblyDetailViewOrientation[] options) =>
            RebarSheet.Facing(doc, assembly, name, title, scale, ViewDetailLevel.Fine, host, rebars, crop, margin, fits, options);

        var plan = Facing("Planta", corners, Margin, v => v.ViewDirection.Z > 0.99, AssemblyDetailViewOrientation.HorizontalDetail, AssemblyDetailViewOrientation.ElevationTop);
        AssemblyDetailViewOrientation[] sides = [AssemblyDetailViewOrientation.DetailSectionA, AssemblyDetailViewOrientation.DetailSectionB];
        // No bloco o recorte deixa ver o começo das estacas; na sapata ele sai depois, para o corte crescer com ela.
        List<XYZ> shown = [.. corners, .. ends, .. cap ? corners.Select(p => p - XYZ.BasisZ * (Paper(12) * scale)) : []];
        List<View> sections = [Facing(cap ? "Corte A-A" : "Corte", shown, 1, v => Math.Abs(v.RightDirection.DotProduct(a)) > 0.99, sides)];
        if (cap)
            sections.Add(Facing("Corte B-B", shown, 1, v => Math.Abs(v.RightDirection.DotProduct(b)) > 0.99, sides));
        var cuts = new ElementId(BuiltInCategory.OST_Sections);
        foreach (View view in cap ? sections : [plan, .. sections])
        {
            // Só a planta do bloco mostra onde passam os cortes; o da sapata é um só, pelo meio.
            if (view.CanCategoryBeHidden(cuts))
                view.SetCategoryHidden(cuts, true);
        }

        plan.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(NameOf(doc, foundation));

        // Com as esperas e as estacas, o meio da montagem cai fora do concreto: o plano da planta sobe para cima dele.
        ColumnSheet.Approach(doc, plan, corners, 5, warnings);
        // Todas as linhas escondidas: as estacas ficam sob o bloco e entram nele.
        foreach (View view in (List<View>)[plan, .. sections])
            view.get_Parameter(BuiltInParameter.VIEW_SHOW_HIDDEN_LINES)?.Set(2);
        // Na planta, só a primeira e a última barra de cada malha, para ela ficar limpa.
        foreach (var set in straight.Concat(upright).Where(r => r.CanApplyPresentationMode(plan)))
            set.SetPresentationMode(plan, RebarPresentationMode.FirstLast);
        doc.Regenerate();

        double PaperOf(double feet) => Millimeters(feet) / scale;
        var faces = Faces(host);
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var details = DetailType(doc, warnings);
        var (mesh, single) = (TagType(doc, "malha", warnings), TagType(doc, "chamada", warnings));
        var (right, up) = (plan.RightDirection, plan.UpDirection);
        // A quantidade só entra na etiqueta quando a posição é um conjunto só; o total está na tabela.
        ElementId TagOf(IGrouping<string, Rebar> mark) => mark.Count() == 1 && mark.First().NumberOfBarPositions > 1 ? mesh : single;

        // As medidas do pilarete ficam 9 mm fora da sapata, e as dela passam para a linha de fora.
        var outer = pedestal is null ? 9 : 17;
        void Stub(View view, XYZ along, XYZ side, string what) => Dimension(doc, view, pedestal!, stub, Faces(pedestal!), along, side,
            9 + PaperOf(corners.Max(p => p.DotProduct(side)) - stub.Max(p => p.DotProduct(side))), style, what, warnings);

        // Planta: largura em cima e comprimento à esquerda; embaixo e à direita, as barras da sapata ou, no bloco, os estribos.
        // No bloco, a cota passa das setas dos cortes, no meio dos lados.
        var (halfA, halfB) = (PaperOf(sizeA) / 2, PaperOf(sizeB) / 2);
        var (x, y) = (Left + halfA, area.Height - Top - halfB);
        Dimension(doc, plan, host, corners, faces, right, up, cap ? 25 : outer, style, "lado a", warnings);
        Dimension(doc, plan, host, corners, faces, up, -right, cap ? 25 : outer, style, "lado b", warnings);
        if (pedestal is not null)
        {
            Stub(plan, right, up, "lado a do pilarete");
            Stub(plan, up, -right, "lado b do pilarete");
        }

        var piles = ModelReader.Piles(doc, foundation);
        PileSpacing(doc, plan, corners, piles, right, up, style, warnings);
        PileSpacing(doc, plan, corners, piles, up, -right, style, warnings);
        var below = halfB + (cap ? 22 : 14);
        foreach (var mark in Marks(cap ? [] : alongA).Concat(Marks(level)))
        {
            var closed = IsTransverse(mark.First());
            var tall = closed ? PaperOf(Extent(Axis(mark.First()), up)) : 0;
            below += tall / 2;
            var at = InPlane(plan, middle) - up * (Paper(below) * scale);
            if (closed)
                Bend(doc, plan, mark, details, at, warnings);
            else
                BendAlong(doc, plan, mark.First(), details, at, right, warnings);
            Tag(doc, plan, mark.First(), TagOf(mark), at - up * (Paper(tall / 2 + 12) * scale), TagOrientation.Horizontal, warnings);
            below += tall / 2 + Row;
        }

        var aside = halfA + (cap ? 28 : 14);
        // As esperas ficam ao lado das outras barras em pé, desdobradas na planta.
        foreach (var (mark, along) in Marks(cap ? [] : alongB).Select(m => (m, up)).Concat(Marks(starters).Select(m => (m, -right))))
        {
            var at = InPlane(plan, middle) + right * (Paper(aside) * scale);
            BendAlong(doc, plan, starters.Contains(mark.First()) ? Upright(mark) : mark.First(), details, at, along, warnings);
            Tag(doc, plan, mark.First(), TagOf(mark), at + right * (Paper(12) * scale), TagOrientation.Vertical, warnings);
            aside += Row + 6;
        }

        Place(doc, sheet, area, plan, middle, x, y, NameOf(doc, foundation), halfA, -(halfB + (cap ? 38 : 20)));
        var next = x + aside + 25;
        var sectionTop = area.Height - Top;
        var firstSection = next;

        // Os cortes à direita da planta, com o topo do concreto na mesma linha.
        for (var i = 0; i < sections.Count; i++)
        {
            var (view, bars, half) = (sections[i], i == 0 ? alongA : [.. alongB, .. upright], i == 0 ? halfA : halfB);
            // A faixa dos estribos vai em cima: embaixo estão as estacas.
            var zone = i == 0 && upright.Count > 0 ? PaperOf(rise) + 6 : 0;
            var (over, under) = (PaperOf(depth) / 2 + PaperOf(rise) + (zone > 0 ? 24 : 10), PaperOf(depth) / 2 + (cap ? 12 : 18));
            foreach (var mark in Marks(cap ? bars : []))
            {
                // As pernas apontam para dentro da peça; a etiqueta fica do lado do trecho reto.
                var (tall, top) = (PaperOf(Extent(Axis(mark.First()), XYZ.BasisZ)), Above(mark));
                var row = top ? over + tall / 2 : -(under + tall / 2);
                var at = InPlane(view, middle) + XYZ.BasisZ * (Paper(row) * scale);
                var (bar, index) = Bend(doc, view, mark, details, at, warnings);
                Tag(doc, view, bar, TagOf(mark), at + XYZ.BasisZ * (Paper((tall / 2 + 9) * (top ? 1 : -1)) * scale), TagOrientation.Horizontal, warnings, index: index);
                (over, under) = top ? (over + tall + Row, under) : (over, under + tall + Row);
            }

            var sloped = host is FamilyInstance;
            // No Corte B-B, uma faixa de estribos de cada lado: do mesmo lado, as linhas de uma passariam sobre o texto da outra.
            var rows = Marks(i == 1 ? level : []);
            Dimension(doc, view, host, corners, faces, XYZ.BasisZ, view.RightDirection, sloped ? 17 : 9 + 17 * (rows.Count / 2), style, "altura", warnings);
            if (pedestal is not null)
                Stub(view, XYZ.BasisZ, view.RightDirection, "altura do pilarete");
            if (sloped)
                EdgeHeight(doc, view, corners, (FamilyInstance)host, faces, style, warnings);
            var center = next + 20 + half;
            var line = sectionTop - Math.Max(0, over - PaperOf(depth) / 2 - 10) - PaperOf(depth) / 2;
            next = stacked ? firstSection : center + half + Between;
            if (i == 0)
            {
                ColumnSheet.Elevations(doc, view, corners, host, warnings);
                Zones(doc, view, corners, upright, view.RightDirection, XYZ.BasisZ, zone, style, warnings);
            }

            // A etiqueta do arranque já traz o espaçamento na planta da sapata.
            foreach (var (mark, k) in rows.Select((m, k) => (m, k)))
            {
                // A faixa de fora só tem linhas nas pontas; uma por estribo passaria sobre o texto da faixa de dentro.
                foreach (var set in mark.Where(r => k > 1 && r.CanApplyPresentationMode(view)))
                    set.SetPresentationMode(view, RebarPresentationMode.FirstLast);
                Zones(doc, view, corners, [.. mark], XYZ.BasisZ, view.RightDirection * (k % 2 == 0 ? -1 : 1), 9 + 17 * (k / 2), style, warnings);
            }

            var letter = CutLetter(doc, sheet);
            view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(cap ? $"CORTE {letter}-{letter}" : "CORTE");
            var place = Place(doc, sheet, area, view, middle, center, line, letter, half, -over);
            if (!cap)
            {
                // Só o nome de cada posição, apontando a barra: a bitola e a quantidade estão na planta.
                var label = TagType(doc, "marca", warnings);
                var bottom = InPlane(view, middle) - XYZ.BasisZ * (depth / 2 + Paper(9) * scale);
                var above = InPlane(view, middle) + XYZ.BasisZ * (depth / 2 + rise / 2) + view.RightDirection * (Paper(22) * scale);
                // A chamada aponta a primeira barra do conjunto: o nome das que o corte atravessa fica do lado dela, e o das outras, do oposto.
                var first = alongB.Count > 0 && (Axis(alongB[0])[0] - middle).DotProduct(view.RightDirection) > 0 ? 1 : -1;
                foreach (var mark in Marks(alongA))
                    Tag(doc, view, mark.First(), label, bottom - view.RightDirection * (first * sizeA / 4), TagOrientation.Horizontal, warnings, leader: true);
                foreach (var mark in Marks(alongB))
                    Tag(doc, view, mark.First(), label, bottom + view.RightDirection * (first * sizeA / 4), TagOrientation.Horizontal, warnings, leader: true);
                // Espera atrás do plano do corte não aparece, e a etiqueta dela também não.
                foreach (var mark in Marks(starters))
                {
                    if (mark.Where(r => (Axis(r)[^1] - view.Origin).DotProduct(view.ViewDirection) < 0).MinBy(r => InPlane(view, Axis(r)[^1]).DistanceTo(above)) is { } shownBar)
                        Tag(doc, view, shownBar, label, above, TagOrientation.Horizontal, warnings, leader: true);
                }

                foreach (var mark in Marks(level))
                    Tag(doc, view, mark.First(), label, above - view.RightDirection * (Paper(44) * scale), TagOrientation.Horizontal, warnings, leader: true);

                view.CropBoxActive = false;
                doc.Regenerate();
                place();
            }

            if (stacked)
                sectionTop = line - under - Under;
        }
    }

    /// <summary>Cota de eixo a eixo das estacas, presa a elas; uma por posição na direção.</summary>
    private static void PileSpacing(Document doc, View view, List<XYZ> corners, List<FamilyInstance> piles, XYZ along, XYZ side, DimensionType style, List<string> warnings)
    {
        var rows = piles.GroupBy(p => Math.Round(((LocationPoint)p.Location).Point.DotProduct(along), 3)).OrderBy(g => g.Key).Select(g => g.First()).ToList();
        if (rows.Count < 2)
            return;
        Try(warnings, "Cota entre estacas", () =>
        {
            var references = new ReferenceArray();
            foreach (var pile in rows)
            {
                var center = Math.Abs(pile.HandOrientation.DotProduct(along)) > 0.99 ? FamilyInstanceReferenceType.CenterLeftRight : FamilyInstanceReferenceType.CenterFrontBack;
                references.Append(pile.GetReferences(center).FirstOrDefault() ?? throw new InvalidOperationException("a família de estaca não tem plano de centro"));
            }

            var origin = InPlane(view, Middle(corners)) + side * (Extent(corners, side) / 2 + Paper(17) * view.Scale);
            using var line = Line.CreateBound(origin - along, origin + along);
            doc.Create.NewDimension(view, line, references, style);
        });
    }

    /// <summary>Altura da borda da sapata piramidal. Os planos da família não têm nome: a cota certa é a que dá a medida do tipo.</summary>
    private static void EdgeHeight(Document doc, View view, List<XYZ> corners, FamilyInstance host, List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, DimensionType style, List<string> warnings)
    {
        var (side, wanted) = (view.RightDirection, host.Symbol.LookupParameter("h1").AsDouble());
        var bottom = faces.Where(f => f.Normal.Z < -0.9999).OrderBy(f => f.Origin.Z).Select(f => f.Reference).FirstOrDefault();
        var origin = InPlane(view, Middle(corners)) + side * (Extent(corners, side) / 2 + Paper(9) * view.Scale);
        using var line = Line.CreateBound(origin - XYZ.BasisZ, origin + XYZ.BasisZ);
        // Os planos de pé não se cotam na vertical.
        if (bottom is not null && host.GetReferences(FamilyInstanceReferenceType.WeakReference).Any(plane => Measures(doc, view, line, bottom, plane, style, wanted)))
            return;
        warnings.Add("Cota da altura da borda: a família da sapata não tem plano nessa altura.");
    }

    private static List<IGrouping<string, Rebar>> Marks(List<Rebar> rebars) => rebars.GroupBy(MarkOf).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();

    private static bool Parallel(Rebar rebar, XYZ direction)
    {
        var longest = Longest(rebar);
        return Math.Abs((longest.GetEndPoint(1) - longest.GetEndPoint(0)).Normalize().DotProduct(direction)) > 0.99;
    }
}
