using Reacao.Catalogs.Slabs;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Armadura calculada de uma nervurada ou laje de vigotas, para as barras de <see cref="ConcreteMemberDesigner.PlateRebars"/>. Áreas em m².</summary>
/// <param name="SolidTop">Em cima da região maciça, m²/m.</param>
/// <param name="SolidBottom">Embaixo da região maciça, m²/m.</param>
/// <param name="Cross">Por nervura, nas transversais; nula = a mesma das outras.</param>
/// <param name="Stirrups">Estribos por nervura (m²/m) e VSd/VRd2, quando as nervuras são vigas no cortante (13.2.4.2).</param>
public readonly record struct RibSteelNeed(double AsPerRib, double AsTopPerRib, double SolidTop = 0, double SolidBottom = 0,
    (double Bottom, double Top)? Cross = null, (double PerMeter, double Ratio)? Stirrups = null);

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>Bitolas da barra adicional da vigota, m (até duas por vigota).</summary>
    private static readonly double[] JoistDiameters = [0.005, 0.0063, 0.008, 0.010, 0.0125, 0.016];

    /// <summary>Aço de baixo que já vem na vigota do catálogo (os dois banzos da treliça ou as barras da vigota armada): m², bitola em m e
    /// quantidade; nulo sem peça escolhida.</summary>
    public static (double Area, double Diameter, int Count)? JoistChord(Plate plate) =>
        plate.System is not { Product: { Length: > 0 } name } system ? null
        : (system.Type, SlabCatalog.Embedded.Find(name)) switch
        {
            (SlabType.Lattice, LatticeGirder g) => (g.BottomChordArea, g.BottomChord / 1000, 2),
            (SlabType.PrecastJoist, PrecastJoist j) => (j.Bars * Math.PI * Math.Pow(j.BarDiameter / 1000, 2) / 4, j.BarDiameter / 1000, j.Bars),
            _ => null,
        };

    /// <summary>
    /// Armadura das lajes para a borda comum (<c>neighbours</c>): a das maciças mais a construtiva das vigotas biapoiadas calculadas.
    /// </summary>
    public static IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)> WithJoists(StructuralModel model,
        IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? solid,
        IReadOnlyDictionary<int, RibSteelNeed>? ribbed)
    {
        var all = solid?.ToDictionary(s => s.Key, s => s.Value) ?? [];
        foreach (var p in model.Plates)
            if (ribbed?.TryGetValue(p.Id, out var rib) == true && rib.AsTopPerRib <= 0 && JoistCrackSteel(p, rib.AsPerRib) is { } crack)
                all[p.Id] = crack;
        return all;
    }

    /// <summary>
    /// Barras da laje como na tela, no quantitativo, no memorial e no Revit: <see cref="RibbedRebars"/> ou <see cref="JoistRebars"/> com a
    /// nervura calculada, <see cref="SlabRebars"/> nas outras.
    /// </summary>
    /// <param name="steel">A armadura das lajes por <see cref="WithJoists"/>.</param>
    public static MemberRebars? PlateRebars(StructuralModel model, int plateId, IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? steel,
        IReadOnlyList<SlabMoment>? moments, IReadOnlyDictionary<int, RibSteelNeed>? ribbed) =>
        ribbed?.TryGetValue(plateId, out var rib) == true
            ? RibbedRebars(model, plateId, rib.AsPerRib, rib.AsTopPerRib, rib.SolidTop, moments, steel, rib.SolidBottom, rib.Cross, rib.Stirrups) ?? JoistRebars(model, plateId, rib.AsPerRib, rib.AsTopPerRib, steel, moments)
            : SlabRebars(model, plateId, steel?.TryGetValue(plateId, out var need) == true ? need : null, moments, steel);

    /// <summary>
    /// Armadura de cima construtiva da vigota biapoiada sobre as vigas de apoio, m²/m nos eixos da placa (só na direção das
    /// vigotas): a que resiste a 0,15 do momento máximo do vão (EN 15037-1, anexo D, item D.3, citada em M. O. Cunha, dissertação,
    /// EESC-USP, 2012, p. 40), com o mínimo de 0,9 cm²/m (NBR 6118, 20.1). Não entra na resistência: segura a fissura sobre a viga.
    /// O braço de cima é tomado igual ao de baixo. NaN = sem barra (<see cref="SlabLayers"/>; com zero sairia a camada mínima). Nula se a placa não é de vigota biapoiada.
    /// </summary>
    public static (double BottomX, double BottomY, double TopX, double TopY)? JoistCrackSteel(Plate plate, double asPerRib)
    {
        if (plate.System is not { Type: SlabType.Lattice or SlabType.PrecastJoist, PinnedRibs: true, RibSpacing: > 0 and var s } system)
            return null;
        var need = Math.Max(SecondaryMinimum, 0.15 * asPerRib / s);
        var alongX = AlongPlateX(plate, system);
        return (double.NaN, double.NaN, alongX || system.TwoWay ? need : double.NaN, !alongX || system.TwoWay ? need : double.NaN);
    }

    /// <summary>Barra adicional da vigota: o que falta de <paramref name="asPerRib"/> depois do aço da peça; nula se ela basta. Antes da
    /// menor área, a bitola cujo mínimo de 9.4.2.5 cabe na viga de borda mais estreita.</summary>
    private static (double Phi, int N)? JoistExtra(StructuralModel model, Plate plate, double asPerRib, (Vector3 Origin, Vector3 Ex, Vector3 Ey, Vector3 Ez) frame,
        (double X0, double X1, double Y0, double Y1) rect, double cover, ConcreteDesignParameters? lb)
    {
        if (asPerRib - (JoistChord(plate)?.Area ?? 0) is not (> 1e-9 and var extra))
            return null;
        int Count(double d) => Math.Max(1, (int)Math.Ceiling(extra / (Math.PI * d * d / 4) - 1e-9));
        var room = new[] { (true, rect.X0), (true, rect.X1), (false, rect.Y0), (false, rect.Y1) }.Where(e => e.Item1 || plate.System!.TwoWay)
            .Select(e => RibEnd(model, plate.Id, frame, rect, e.Item1, e.Item2, JoistDiameters[0], 0, cover, lb).Half).Where(half => half > 0)
            .Select(half => 2 * half - cover).DefaultIfEmpty(double.PositiveInfinity).Min();
        bool Anchors(double d) => lb is null || Anchorage.Necessary(d, lb, 0, 1) <= room + 1e-9;
        return JoistDiameters.Select(d => (Phi: d, N: Count(d))).Where(x => x.N <= 2).OrderBy(x => !Anchors(x.Phi)).ThenBy(x => x.N * x.Phi * x.Phi).Append((Phi: JoistDiameters[^1], N: Count(JoistDiameters[^1]))).First();
    }

    // Parte da barra adicional a ancorar na viga de borda: ela leva sozinha a força do apoio, porque o aço da vigota pode parar na
    // ponta da peça. FSd = 1,5·V com V = 4·M/ℓ na biapoiada (1,5·4·0,9 = 5,4) e 12·M/ℓ na engastada, como nas outras lajes.
    private static double JoistSupportRatio(Plate plate, double asPerRib, (double Phi, int N) bars, double cover, double span) => bars.N == 0 ? 0
        : Math.Min(1, (plate.System!.PinnedRibs ? 5.4 : 16.2) * (plate.Thickness - cover - bars.Phi / 2) / span * asPerRib / (bars.N * Math.PI * bars.Phi * bars.Phi / 4));

    private static bool AlongPlateX(Plate plate, SlabSystem system) =>
        Math.Abs(Vector3.Dot(Frame(plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX }).Ex, plate.DesignAxes().X)) > 0.707;

    /// <summary>
    /// Barras da laje treliçada ou de vigota armada, nas mesmas marcas de <see cref="RibbedRebars"/>: N1, a barra adicional da vigota
    /// (o que falta de <paramref name="asPerRib"/> depois dos banzos inferiores da treliça, contados com o fyd do CA-50); N3/N4, os
    /// negativos na direção das vigotas, quando o cálculo os dá (vigota contínua); na biapoiada, os construtivos (<see cref="JoistCrackSteel"/>;
    /// a vizinha em <paramref name="neighbours"/>, por <see cref="WithJoists"/>, evita o N3 em dobro); N5/N6, a malha da capa (20.1: 0,9 cm²/m),
    /// emendada por traspasse sobre a viga com a da laje vizinha que também tem capa.
    /// N7, as barras das nervuras de travamento (<see cref="CrossRibs"/>). As vigotas ficam a meio entre-eixo da borda, como no cálculo. Nulo se a placa não é desse tipo ou falta medida.
    /// shortcut: vigotas pelo retângulo envolvente, sem reforço nas aberturas; trocar quando a paginação das vigotas estiver no modelo.
    /// </summary>
    public static MemberRebars? JoistRebars(StructuralModel model, int plateId, double asPerRib, double asTopPerRib,
        IReadOnlyDictionary<int, (double BottomX, double BottomY, double TopX, double TopY)>? neighbours = null, IReadOnlyList<SlabMoment>? moments = null)
    {
        if (model.Plates.FirstOrDefault(p => p.Id == plateId) is not { Kind: PlateKind.Slab } plate || !IsConcrete(plate.Material)
            || plate.System is not { Type: SlabType.Lattice or SlabType.PrecastJoist, RibSpacing: > 0 and var s, Topping: > 0 and var hf } system)
            return null;
        var criteria = ConcreteCriteria.ForSlab(model, plate);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab);
        var h = plate.Thickness;
        // Mesmo eixo do desenho e da grelha das vigotas: a direção da laje ou, sem ela, o x da placa.
        var frame = Frame(plate with { LocalAxisX = system.Direction ?? plate.LocalAxisX });
        var (origin, ex, ey, ez) = frame;
        var rect = Rect(frame, plate.Outline);
        var list = new List<RebarPlacement>();

        var openings = (plate.Openings ?? []).Select(o => Rect(frame, o)).ToList();

        // Barras paralelas a partir de "first", cada uma de From a To na posição dela, cortadas a um cobrimento das aberturas; as
        // seguidas com os mesmos trechos formam um conjunto.
        void Add(string mark, double phi, bool alongX, Func<double, (double From, double To)> ends, double first, double z, int count, double spacing)
        {
            Vector3 G(double t, double across) => origin + (alongX ? ex * t + ey * across : ex * across + ey * t) + ez * z;
            var groups = new List<(int First, int Count, List<(double From, double To)> Pieces)>();
            for (var k = 0; k < count; k++)
            {
                var at = first + k * spacing;
                List<(double From, double To)> pieces = [ends(at)];
                foreach (var (a0, a1, f, t) in openings.Select(o => alongX ? (o.Y0, o.Y1, o.X0, o.X1) : (o.X0, o.X1, o.Y0, o.Y1)).Where(o => at > o.Item1 - cover && at < o.Item2 + cover))
                    pieces = [.. pieces.SelectMany(p => new[] { (p.From, Math.Min(p.To, f - cover)), (Math.Max(p.From, t + cover), p.To) }).Where(p => p.Item2 - p.Item1 > 2 * cover)];
                if (groups.Count > 0 && groups[^1].Pieces.SequenceEqual(pieces))
                    groups[^1] = groups[^1] with { Count = groups[^1].Count + 1 };
                else
                    groups.Add((k, 1, pieces));
            }

            foreach (var (g, n, pieces) in groups)
                list.AddRange(pieces.Select(p => new RebarPlacement(mark, RebarKind.Longitudinal, phi, [G(p.From, first + g * spacing), G(p.To, first + g * spacing)],
                    0, 0, BeamDetailing.MandrelDiameter(phi), n, spacing, alongX ? ey : ex)));
        }

        var lb = Fck(plate.Material) is { } strength ? new ConcreteDesignParameters(strength) : null;
        if (JoistExtra(model, plate, asPerRib, frame, rect, cover, lb) is var (phi, n))
        {
            var gap = Math.Max(0.02, phi) + phi;
            void Joists(bool alongX)
            {
                var (from, to, a0, a1) = alongX ? (rect.X0, rect.X1, rect.Y0, rect.Y1) : (rect.Y0, rect.Y1, rect.X0, rect.X1);
                var count = (int)Math.Ceiling((a1 - a0) / s - 0.5 - 1e-6);
                var ratio = JoistSupportRatio(plate, asPerRib, (phi, n), cover, to - from);
                var (e0, e1) = (RibEnd(model, plateId, frame, rect, alongX, from, phi, ratio, cover, lb), RibEnd(model, plateId, frame, rect, alongX, to, phi, ratio, cover, lb));
                var (z, first) = (-h / 2 + cover + phi / 2, list.Count);
                for (var k = 0; k < n; k++)
                    Add(alongX ? "N1" : "N2", phi, alongX, _ => (from - e0.Beyond, to + e1.Beyond), a0 + s / 2 + (k - (n - 1) / 2.0) * gap, z, count, s);
                // Gancho na ponta que chega à viga de borda; a cortada numa abertura fica reta.
                var along = alongX ? ex : ey;
                for (var i = first; i < list.Count; i++)
                {
                    var bar = list[i];
                    bool At(Vector3 p, double t) => Math.Abs(Vector3.Dot(p - origin, along) - t) < 1e-6;
                    IEnumerable<Vector3> Upturn(Vector3 end, Vector3 inward) => HookPoints(end, inward, bar.Direction, ez, phi, h / 2 - cover - phi / 2 - z);
                    list[i] = bar with { Points = [.. e0.Hook && At(bar.Points[0], from - e0.Beyond) ? Upturn(bar.Points[0], along).Reverse() : [], .. bar.Points,
                        .. e1.Hook && At(bar.Points[1], to + e1.Beyond) ? Upturn(bar.Points[1], along * -1) : []] };
                }
            }

            Joists(true);
            if (system.TwoWay)
                Joists(false);
        }

        // Nervuras transversais de travamento da treliçada, construtivas, apoiadas na base da vigota.
        if (CrossRibs(plate) is { Count: > 0 } cross)
        {
            var (step, each, thin) = (cross.Spacing, cross.Bars / 2, cross.Diameter);
            foreach (var (z, rows) in new[] { (-h / 2 + JoistBase + thin / 2, cross.Bars == 2 ? 2 : each), (h / 2 - hf - thin / 2, cross.Bars == 2 ? 0 : each) })
                for (var k = 0; k < rows; k++)
                    Add("N7", thin, false, _ => (rect.Y0 - SlabDetailing.SupportExtension, rect.Y1 + SlabDetailing.SupportExtension),
                        rect.X0 + step + (k - 0.5) * (cross.Width - 2 * 0.015 - thin), z, cross.Count, step);
        }

        // Negativos como na maciça, só na direção das vigotas.
        var crack = asTopPerRib > 0 ? null : JoistCrackSteel(plate, asPerRib);
        if (asTopPerRib > 0 || crack is not null)
        {
            var alongPlateX = AlongPlateX(plate, system);
            var need = asTopPerRib / s;
            if (SlabRebars(model, plateId, crack ?? (0, 0, alongPlateX || system.TwoWay ? need : 0, !alongPlateX || system.TwoWay ? need : 0), crack is null ? moments : null, neighbours) is { } top)
                list.AddRange(top.Bars.Where(b => IsNegative(b) && (system.TwoWay || Run(b) is var (a, c) && Math.Abs(Vector3.Dot((c - a).Normalized(), ex)) > 0.707)));
        }

        // Com força concentrada na capa, a malha é a dela (RibbedFlange).
        var meshNeed = RibbedFlange(model, plate)?.As ?? SecondaryMinimum;
        if (ChooseLayer(criteria, meshNeed, hf, main: false) is { } mesh)
        {
            var (z, e) = (h / 2 - hf / 2, cover + mesh.Diameter / 2);
            int Count(double width) => (int)Math.Floor((width - 2 * e) / mesh.Spacing + 1e-9) + 1;
            // Traspasse com a malha da vizinha (9.5.2.2), todas as barras na mesma seção; as duas não caem na mesma linha, e a distância
            // livre vai até meio passo. Cada laje entra metade na outra. Sem vizinha com capa, a barra para a um cobrimento da borda.
            var lap = Fck(plate.Material) is { } fck ? Laps.Tension(mesh.Diameter, new ConcreteDesignParameters(fck), 100, meshNeed, mesh.AreaPerMeter, mesh.Spacing / 2) : 80 * mesh.Diameter;
            var beside = model.Plates.Where(p => p.Id != plateId && p.Kind == PlateKind.Slab && IsConcrete(p.Material)
                && p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist } && p.Outline.All(q => Math.Abs(Vector3.Dot(q - origin, ez)) < 1e-3))
                .Select(p => Rect(frame, p.Outline)).ToList();
            (double From, double To) Ends(bool alongX, double at)
            {
                const double tol = 0.02;
                var near = beside.Select(o => alongX ? (A0: o.Y0, A1: o.Y1, T0: o.X0, T1: o.X1) : (A0: o.X0, A1: o.X1, T0: o.Y0, T1: o.Y1)).Where(o => at > o.A0 && at < o.A1).ToList();
                var (lo, hi) = alongX ? (rect.X0, rect.X1) : (rect.Y0, rect.Y1);
                double Into(IEnumerable<double> widths) => widths.Select(w => Math.Min(lap / 2, w - cover)).DefaultIfEmpty(-cover).Max();
                return (lo - Into(near.Where(o => Math.Abs(o.T1 - lo) < tol).Select(o => o.T1 - o.T0)), hi + Into(near.Where(o => Math.Abs(o.T0 - hi) < tol).Select(o => o.T1 - o.T0)));
            }

            Add("N5", mesh.Diameter, true, at => Ends(true, at), rect.Y0 + e, z, Count(rect.Y1 - rect.Y0), mesh.Spacing);
            Add("N6", mesh.Diameter, false, at => Ends(false, at), rect.X0 + e, z - mesh.Diameter, Count(rect.X1 - rect.X0), mesh.Spacing);
        }

        return new MemberRebars(plateId, cover, Distinct(list));
    }
}
