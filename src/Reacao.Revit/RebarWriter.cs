using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Elemento de concreto que recebe a armadura.</summary>
/// <param name="Name">Para os avisos: "da viga 3", "da fundação 1".</param>
/// <param name="Element">Nulo quando o elemento não está no projeto.</param>
/// <param name="Axes">Direções em que a posição das barras fica presa às faces; vazio na barra, que usa a dos estribos.</param>
internal sealed record RebarHost(string Name, Element? Element, IReadOnlyList<RevitRebar> Rebars, IReadOnlyList<XYZ> Axes)
{
    /// <summary>As barras, sempre a mais antiga entre as cópias de mesmo número, e as fundações do pacote que têm armadura.</summary>
    public static List<RebarHost> Of(Document doc, RevitPackage package)
    {
        var bars = ModelReader.Bars(doc).Where(b => BarNumbers.Of(b) is not null).GroupBy(b => BarNumbers.Of(b)!.Value).ToDictionary(g => g.Key, g => g.First());
        var slabs = ModelReader.Slabs(doc);
        return package.Rebars.GroupBy(r => r.Bar).Select(g => (Id: g.Key, Element: bars.GetValueOrDefault(g.Key), Rebars: g.ToList()))
            .Select(g => new RebarHost($"{(g.Element?.Category.BuiltInCategory switch { BuiltInCategory.OST_StructuralColumns => "do pilar", null => "da barra", _ => "da viga" })} {g.Id}", g.Element, g.Rebars, []))
            .Concat(package.Slabs.Select(s => (Slab: s, Rebars: s.Rebars.Where(s.InPedestal).ToList())).Where(p => p.Rebars.Count > 0)
                .Select(p => new RebarHost($"do pilarete da fundação {p.Slab.Number}", ModelReader.Pedestal(doc, p.Slab.Number), p.Rebars, [])))
            .Concat(package.Slabs.Where(s => s.Rebars.Count > 0).Select(s =>
            {
                var side = (ModelWriter.Feet(s.Outline[1]) - ModelWriter.Feet(s.Outline[0])).Normalize();
                return new RebarHost($"{(s.Foundation ? "da fundação" : "da laje")} {s.Number}",
                    s.Foundation ? ModelReader.Foundation(doc, s.Number) : slabs.Find(f => BarNumbers.Of(f) == s.Number && !ModelReader.IsFoundation(f)), s.Rebars.Where(r => !s.InPedestal(r)).ToList(), [side, XYZ.BasisZ.CrossProduct(side), XYZ.BasisZ]);
            })).ToList();
    }
}

/// <summary>
/// Cria as armaduras do pacote como Rebar nativo em cada elemento. As que o Reação criou antes nele são ajustadas no lugar,
/// porque detalhes de dobra, etiquetas e a montagem da folha morrem com o vergalhão apagado; só a que não se ajusta é refeita. As
/// lançadas à mão ficam. Precisa de transação aberta.
/// </summary>
internal sealed class RebarWriter(Document doc)
{
    /// <summary>Continua o anterior, com o que ele guardou das folhas.</summary>
    public RebarWriter(Document doc, RebarWriter before)
        : this(doc) => (_details, _labels, _heirs) = (before._details, before._labels, before._heirs);

    /// <summary>Quanto a barra pode ficar fora do lugar do pacote antes de ser refeita (m): o Revit encosta a do pilar na dobra do estribo.</summary>
    private const double Tolerance = 0.020;

    private readonly List<string> _warnings = [];
    private readonly List<(string Host, RevitRebar Source, Rebar Rebar, XYZ Axis)> _held = [];

    public void Apply(IReadOnlyList<RebarHost> targets)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
        using var hookCollector = new FilteredElementCollector(doc);
        var hooks = hookCollector.OfClass(typeof(RebarHookType)).Cast<RebarHookType>().Where(h => h.Style == RebarStyle.StirrupTie).ToList();

        var (noType, noHook, otherSteel) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        foreach (var target in targets)
        {
            if (target.Element is not { } host)
            {
                _warnings.Add($"Armadura {target.Name}: o elemento não está no Revit.");
                continue;
            }

            if (!RebarHostData.IsValidHost(host))
            {
                _warnings.Add($"Armadura {target.Name}: o elemento do Revit não aceita vergalhão; confira se o material dele é concreto.");
                continue;
            }

            var old = Existing(doc, [host.Id]).Select(doc.GetElement).Cast<Rebar>().ToList();
            var (kept, created) = (new List<(RevitRebar Source, Rebar Rebar)>(), new List<(RevitRebar Source, Rebar Rebar)>());
            var pending = new List<(RevitRebar Source, RebarBarType Type, RebarHookType? Hook)>();
            foreach (var r in target.Rebars)
            {
                if (TypeOf(types, r) is var type && (type is null || !IsSteel(type, r)) && Make(types, r) is { } made)
                {
                    types.Add(made);
                    type = made;
                }

                if (type is null)
                {
                    noType.Add($"{r.Diameter * 1000:0.#} mm {r.Steel}");
                    continue;
                }

                if (!IsSteel(type, r))
                    otherSteel.Add($"{r.Diameter * 1000:0.#} mm {r.Steel} saiu como \"{type.Name}\"");
                var hook = r.HookAngle > 0 ? hooks.FirstOrDefault(h => Math.Abs(h.HookAngle - r.HookAngle) < 0.01) : null;
                if (r.HookAngle > 0 && hook is null)
                    noHook.Add($"{r.HookAngle * 180 / Math.PI:0}°");
                if (Nearest(old, r, anyMark: host is Floor f && !ModelReader.IsFoundation(f)) is { } rebar && Adjust(rebar, r, type))
                {
                    old.Remove(rebar);
                    kept.Add((r, rebar));
                }

                pending.Add((r, type, hook));
            }

            // Duas vezes: a face a que uma ponta se prende só chega ao lugar depois da primeira.
            for (var pass = 0; pass < 2 && (pass == 0 || kept.Exists(k => Distance(k.Rebar, k.Source) > ModelReader.ToFeet(0.0005))); pass++)
            {
                Follow(kept);
                Hold(target, kept, already: true);
                if (kept.Count > 0)
                    doc.Regenerate();
            }

            var moved = kept.Where(k => Distance(k.Rebar, k.Source) > ModelReader.ToFeet(Tolerance)).ToList();
            kept = kept.Except(moved).ToList();
            var gone = old.Concat(moved.Select(m => m.Rebar)).ToList();
            var ghosts = gone.Select(r => (r.Id, Bar: new RevitGoneRebar(RebarSheet.MarkOf(r), ModelReader.Meters(RebarSheet.Axis(r)[0]), moved.Find(m => m.Rebar.Id == r.Id).Source))).ToList();
            if (moved.Count > 0)
            {
                // Em viga e pilar não há direção para medir: sai a maior distância.
                string Off((RevitRebar Source, Rebar Rebar) m) => string.Join("; ", target.Axes.Select(a => (Here: Reach(m.Rebar, a), There: Reach(m.Source, a)))
                    .Select(r => $"{ModelReader.ToMeters(r.Here.Low - r.There.Low) * 1000:0} e {ModelReader.ToMeters(r.Here.High - r.There.High) * 1000:0} mm"));
                _warnings.Add($"Armadura {target.Name}: criadas de novo por não chegarem ao lugar: {string.Join(", ", moved.GroupBy(m => m.Source.Mark).Select(g => $"{g.Count()} {g.Key}{(target.Axes.Count > 0 ? $" ({Off(g.First())})" : $" (até {ModelReader.ToMeters(g.Max(m => Distance(m.Rebar, m.Source))) * 1000:0} mm)")}"))}.");
            }

            doc.Delete(gone.Select(r => r.Id).ToList());
            _held.RemoveAll(h => !h.Rebar.IsValidObject);
            foreach (var (r, type, hook) in pending.Where(p => !kept.Exists(k => ReferenceEquals(k.Source, p.Source))))
            {
                if (Create(r, host, target.Name, type, hook) is { } rebar)
                    created.Add((r, rebar));
            }

            // O Revit aceita criar a barra que o pino do tipo não deixa dobrar, e ao regenerar ela fica sem eixo.
            doc.Regenerate();
            foreach (var bent in created.Where(c => c.Rebar.GetShapeDrivenAccessor().ComputeDrivingCurves().Count == 0).ToList())
            {
                _warnings.Add($"Armadura {bent.Source.Mark} {target.Name}: ficou de fora; o pino de dobramento do tipo \"{doc.GetElement(bent.Rebar.GetTypeId()).Name}\" não cabe na dobra dela.");
                created.Remove(bent);
                doc.Delete(bent.Rebar.Id);
            }

            Hold(target, created);
            foreach (var (source, rebar) in kept.Concat(created).Where(k => k.Source.Count > 1))
                RebarSheet.Try(_warnings, $"Armadura {source.Mark} {target.Name}, lugar das barras do conjunto", () => Spread(rebar, source));
            var heirs = RevitRebarHeirs.Match(ghosts.Select(g => g.Bar).ToList(), created.Select(c => c.Source).ToList());
            var alone = new List<(ElementId Id, string Mark)>();
            foreach (var ((id, bar), heir) in ghosts.Zip(heirs))
            {
                if (heir is { } index)
                    _heirs[id] = created[index].Rebar.Id;
                else
                    alone.Add((id, bar.Mark));
            }

            if (alone.Count > 0)
            {
                static string Marks(IEnumerable<(ElementId Id, string Mark)> bars) => string.Join(", ", bars.Select(b => b.Mark).Distinct().Order(StringComparer.Ordinal));
                var drawn = alone.Where(a => _details.Exists(d => d.Rebar == a.Id) || _labels.Exists(l => l.Rebar == a.Id)).ToList();
                _warnings.Add($"Armadura {target.Name}: barras antigas apagadas sem outra no lugar, de {Marks(alone)}." +
                    (drawn.Count > 0 ? $" Na folha, refaça o detalhe de dobra ou a etiqueta de {Marks(drawn)}, se a posição ainda existir." : ""));
            }

            if (doc.GetElement(host.AssemblyInstanceId) is AssemblyInstance assembly && created.Count > 0)
                assembly.AddMemberIds(created.Select(c => c.Rebar.Id).ToList());
        }

        if (noType.Count > 0)
            _warnings.Add($"Falta no projeto o tipo de vergalhão, e estas armaduras ficaram de fora: {string.Join(", ", noType)}.");
        if (noHook.Count > 0)
            _warnings.Add($"Falta no projeto o gancho de estribo de {string.Join(", ", noHook)}; os estribos saíram sem gancho.");
        if (otherSteel.Count > 0)
            _warnings.Add($"AÇO ERRADO NAS LISTAS: o projeto não tem vergalhão desta bitola com o aço pedido, e o Revit não aceitou criar: {string.Join(", ", otherSteel)}. Crie o tipo e receba de novo antes de usar as folhas.");
    }

    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Se alguma barra saiu do lugar ao gravar: acontece na primeira vez que o estribo encosta nas barras, e receber de novo acerta.</summary>
    public bool Moved => _held.Exists(h => Off(h) > ModelReader.ToFeet(0.0005));

    private static double Off((string Host, RevitRebar Source, Rebar Rebar, XYZ Axis) held)
    {
        var ((low, high), (from, to)) = (Reach(held.Rebar, held.Axis), Reach(held.Source, held.Axis));
        return Math.Max(Math.Abs(low - from), Math.Abs(high - to));
    }

    /// <summary>Avisos, com a posição das barras conferida depois de gravada a transação, que ainda pode mover as faces da peça.</summary>
    public List<string> Check()
    {
        var millimeter = ModelReader.ToFeet(0.001);
        foreach (var bar in _held.GroupBy(h => h.Host))
        {
            var moved = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var (_, source, rebar, axis) in bar)
            {
                var ((low, high), (from, to)) = (Reach(rebar, axis), Reach(source, axis));
                if (Math.Max(Math.Abs(low - from), Math.Abs(high - to)) > millimeter)
                    moved.Add($"{source.Mark} ({ModelReader.ToMeters(low - from) * 1000:0} e {ModelReader.ToMeters(high - to) * 1000:0} mm nas pontas)");
            }

            if (moved.Count > 0)
                _warnings.Add($"Armadura {bar.Key}: o Revit não manteve a posição de {string.Join(", ", moved)}.");
            // Com as pontas certas ao longo da peça, a barra ainda pode estar fora de lado.
            var aside = bar.Where(h => !h.Source.Stirrup && Distance(h.Rebar, h.Source) > 5 * millimeter).DistinctBy(h => h.Rebar.Id).ToList();
            if (aside.Count > 0)
                _warnings.Add($"Armadura {bar.Key}: o traçado de {string.Join(", ", aside.Select(h => h.Source.Mark).Distinct())} saiu até {ModelReader.ToMeters(aside.Max(h => Distance(h.Rebar, h.Source))) * 1000:0} mm do lugar do Reação.");
        }

        foreach (var bar in _held.Where(h => h.Source.Places.Count > 0).DistinctBy(h => h.Rebar.Id).GroupBy(h => h.Host))
        {
            var off = bar.Select(h => (h.Source.Mark, Off: h.Source.Places.Select((p, i) => (Points: p, Axis: RebarSheet.Axis(h.Rebar, i + 1)))
                .Max(p => p.Points.Max(q => p.Axis.Min(ModelWriter.Feet(q).DistanceTo))))).Where(h => h.Off > 5 * millimeter).ToList();
            if (off.Count > 0)
                _warnings.Add($"Armadura {bar.Key}: barras dos conjuntos {string.Join(", ", off.Select(o => o.Mark).Distinct())} saíram até {ModelReader.ToMeters(off.Max(o => o.Off)) * 1000:0} mm do lugar do Reação.");
        }

        return _warnings;
    }

    /// <summary>
    /// Das barras que o Revit acusou fora da peça ao gravar, as que terminaram mesmo fora dela, com a peça e a marca. O aviso dele não
    /// diz nem uma nem outra, e sai também para a barra no lugar certo: a laje unida à viga tira do volume dela a faixa do topo, onde fica
    /// a armadura negativa. Por isso a barra dentro de uma peça unida conta como dentro.
    /// </summary>
    public static List<string> Outside(Document doc, IEnumerable<RebarHost> targets, IReadOnlySet<ElementId> accused)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        using var inside = new SolidCurveIntersectionOptions();
        bool Touches(Element host, Rebar bar) => RebarSheet.Solids(host, options).Where(s => s.Solid.Volume > 0).Any(s =>
            new[] { 0, bar.NumberOfBarPositions - 1 }.Distinct().SelectMany(i => bar.GetTransformedCenterlineCurves(false, false, false, MultiplanarOption.IncludeOnlyPlanarCurves, i))
                .Any(c => s.Solid.IntersectWithCurve(c.CreateTransformed(s.At.Inverse), inside).SegmentCount > 0));

        // O acusado pode não ser do pacote: a barra que o usuário pôs numa peça que mudou de lugar também entra no aviso.
        var names = targets.Where(t => t.Element is not null).DistinctBy(t => t.Element!.Id).ToDictionary(t => t.Element!.Id, t => t.Name);
        return accused.Select(doc.GetElement).OfType<Rebar>().Where(r => doc.GetElement(r.GetHostId()) is { } host && !JoinGeometryUtils.GetJoinedElements(doc, host).Select(doc.GetElement).Prepend(host).Any(e => Touches(e, r))).GroupBy(r => r.GetHostId())
            .Select(g => $"Armadura {names.GetValueOrDefault(g.Key, $"da peça {g.Key}")}: ficou fora da peça {string.Join(", ", g.Select(r => $"{RebarSheet.MarkOf(r)} (vergalhão {r.Id})"))}. Confira o lugar da peça no Revit.").ToList();
    }

    /// <summary>Armaduras que o Reação criou nestes elementos.</summary>
    public static List<ElementId> Existing(Document doc, IEnumerable<RebarHost> hosts) =>
        Existing(doc, hosts.Where(h => h.Element is not null).Select(h => h.Element!.Id).ToHashSet());

    /// <inheritdoc cref="Existing(Document, IEnumerable{RebarHost})"/>
    public static List<ElementId> Existing(Document doc, HashSet<ElementId> hosts)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(Rebar)).Cast<Rebar>().Where(r => BarNumbers.Of(r) is not null && hosts.Contains(r.GetHostId())).Select(r => r.Id).ToList();
    }

    private static RebarBarType? TypeOf(List<RebarBarType> types, RevitRebar r)
    {
        // Os nomes variam com o template ("10.0 CA-50", "ø10 CA50"): o aço decide só entre os do diâmetro certo.
        var same = types.Where(t => Math.Abs(ModelReader.ToMeters(t.BarNominalDiameter) - r.Diameter) < 2e-4).ToList();
        return same.FirstOrDefault(t => IsSteel(t, r)) ?? same.FirstOrDefault();
    }

    /// <summary>
    /// O tipo que falta, copiado do mais próximo do mesmo aço, com o pino de dobramento da NBR 6118:2023, Tabela 9.1: a lista de aço sai do nome do tipo, e
    /// trocar a classe mudaria a compra. Nulo se o Revit não aceita.
    /// </summary>
    private RebarBarType? Make(List<RebarBarType> types, RevitRebar r)
    {
        var diameter = ModelReader.ToFeet(r.Diameter);
        var source = types.OrderByDescending(t => IsSteel(t, r)).ThenBy(t => Math.Abs(t.BarNominalDiameter - diameter)).FirstOrDefault();
        if (source is null)
            return null;
        var name = string.Create(CultureInfo.InvariantCulture, $"{r.Diameter * 1000:0.#} {r.Steel}");
        // O nome pode estar num tipo de outra bitola: há template com "25 CA-50" de 32 mm.
        if (types.Exists(t => RevitNames.Key(t.Name) == RevitNames.Key(name)))
            name += " (Reação)";
        using var attempt = new SubTransaction(doc);
        attempt.Start();
        try
        {
            var type = (RebarBarType)source.Duplicate(name);
            var bend = diameter * RevitRebarBends.PinOf(r.Diameter, r.Steel);
            void Bends() => (type.StandardBendDiameter, type.StandardHookBendDiameter, type.StirrupTieBendDiameter) = (bend, bend, bend);
            // O Revit não aceita pino menor que a barra em nenhum momento.
            if (diameter > source.BarNominalDiameter)
                Bends();
            (type.BarNominalDiameter, type.BarModelDiameter) = (diameter, diameter);
            Bends();
            attempt.Commit();
            _warnings.Add($"Tipo de vergalhão criado no projeto, que não tinha {r.Diameter * 1000:0.#} mm {r.Steel}: \"{name}\", copiado de \"{source.Name}\".{(IsSteel(source, r) ? "" : " O projeto não tem outra bitola deste aço: confira o material do tipo.")}");
            return type;
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            attempt.RollBack();
            return null;
        }
    }

    private static bool IsSteel(RebarBarType type, RevitRebar r)
    {
        static string Plain(string name) => RevitNames.Key(name).Replace("-", "", StringComparison.Ordinal);
        return Plain(type.Name).Contains(Plain(r.Steel), StringComparison.Ordinal);
    }

    /// <summary>
    /// Leva inteira a barra que saiu do lugar: a espera de canto dobra na diagonal, sem face da peça a que se prender, e o Revit a
    /// arrasta com o contorno.
    /// </summary>
    private void Follow(List<(RevitRebar Source, Rebar Rebar)> kept)
    {
        static XYZ Center(IReadOnlyCollection<XYZ> points) => points.Aggregate(XYZ.Zero, (a, b) => a + b) / points.Count;
        foreach (var (source, rebar) in kept.Where(k => k.Source.Radius == 0 && Distance(k.Rebar, k.Source) > ModelReader.ToFeet(Tolerance)))
        {
            var curves = rebar.GetShapeDrivenAccessor().ComputeDrivingCurves();
            var here = curves.Select(c => c.GetEndPoint(0)).ToList();
            if (!source.Stirrup || source.Points.Count == 2)
                here.Add(curves[^1].GetEndPoint(1));
            if (here.Count != source.Points.Count)
                continue;
            ElementTransformUtils.MoveElement(doc, rebar.Id, Center(source.Points.Select(ModelWriter.Feet).ToList()) - Center(here));
        }

        doc.Regenerate();
    }

    /// <param name="OnBar">Eixo da barra que aparece na planta da laje, com o desenho em cima dela; nulo nas outras folhas.</param>
    private sealed record Detail(ElementId Id, ElementId View, ElementId Type, XYZ Position, XYZ? Center, double Rotation, ElementId Rebar, List<XYZ>? OnBar);

    private static List<XYZ> ShownAxis(Rebar bar, View view) => RebarSheet.Axis(bar, SlabSheet.Shown(bar, view));

    /// <param name="Zone">Faixa de estribos, que é do conjunto e não se refaz só com a etiqueta.</param>
    private sealed record SheetTag(ElementId Id, ElementId View, ElementId Type, XYZ Head, TagOrientation Orientation, bool Leader, RebarPresentationMode? Mode, bool Zone, bool Shown, ElementId Rebar);

    private readonly List<Detail> _details = [];
    private readonly List<SheetTag> _labels = [];
    private readonly Dictionary<ElementId, ElementId> _heirs = [];

    /// <summary>Detalhes de dobra e etiquetas das folhas. Vai antes de mudar a peça, que já leva as barras e as etiquetas junto.</summary>
    public void Remember(IEnumerable<RebarHost> targets)
    {
        var rebars = Existing(doc, targets);
        using var collector = new FilteredElementCollector(doc);
        foreach (var detail in collector.OfCategory(BuiltInCategory.OST_RebarBendingDetails).WhereElementIsNotElementType().Where(RebarBendingDetail.IsBendingDetail))
        {
            if (RebarBendingDetail.GetHost(detail).ElementId is var rebar && rebars.Contains(rebar))
                _details.Add(new(detail.Id, detail.OwnerViewId, detail.GetTypeId(), RebarBendingDetail.GetPosition(detail), CenterOf(detail), RebarBendingDetail.GetRotation(detail), rebar,
                    IsSlab(rebar) ? ShownAxis((Rebar)doc.GetElement(rebar), (View)doc.GetElement(detail.OwnerViewId)) : null));
        }

        using var filter = new ElementClassFilter(typeof(IndependentTag));
        foreach (var rebar in rebars.Select(doc.GetElement).Cast<Rebar>())
        {
            foreach (var tag in rebar.GetDependentElements(filter).Select(doc.GetElement).OfType<IndependentTag>().Where(t => !RebarBendingDetail.IsBendingDetail(t)))
            {
                RebarPresentationMode? mode = doc.GetElement(tag.OwnerViewId) is View view && rebar.CanApplyPresentationMode(view) ? rebar.GetPresentationMode(view) : null;
                _labels.Add(new(tag.Id, tag.OwnerViewId, tag.GetTypeId(), tag.TagHeadPosition, tag.TagOrientation, tag.HasLeader, mode,
                    tag.MultiReferenceAnnotationId != ElementId.InvalidElementId, CenterOf(tag) is not null, rebar.Id));
            }
        }
    }

    /// <summary>
    /// Devolve ao lugar os detalhes de dobra e as etiquetas das folhas, que o Revit leva com a barra quando ela muda, e refaz os das
    /// barras que tiveram de ser criadas de novo. Em transação própria, porque isso só acontece ao gravar a mudança.
    /// </summary>
    public void RestoreDetails()
    {
        var centers = new List<(Element Detail, XYZ Center)>();
        foreach (var (id, view, type, position, center, rotation, rebar, onBar) in _details)
        {
            // Na planta da laje o desenho anda com a barra.
            if (onBar is not null && doc.GetElement(HeirOf(rebar) ?? rebar) is Rebar bar)
            {
                var axis = ShownAxis(bar, (View)doc.GetElement(view));
                if (doc.GetElement(id) is not null && axis.Count == onBar.Count && axis.Zip(onBar).All(p => p.First.DistanceTo(p.Second) < ModelReader.ToFeet(0.001)))
                    continue;
                if (doc.GetElement(id) is not null)
                    doc.Delete(id);
                SlabSheet.Unfold(doc, (View)doc.GetElement(view), bar, (RebarBendingDetailType)doc.GetElement(type), _warnings);
                continue;
            }

            if (doc.GetElement(id) is { } detail)
            {
                if (!RebarBendingDetail.GetPosition(detail).IsAlmostEqualTo(position))
                    RebarBendingDetail.SetPosition(detail, position);
                if (Math.Abs(RebarBendingDetail.GetRotation(detail) - rotation) > 1e-9)
                    RebarBendingDetail.SetRotation(detail, rotation);
                if (center is not null)
                    centers.Add((detail, center));
            }
            else if (HeirOf(rebar) is { } heir)
            {
                RebarSheet.Try(_warnings, $"Detalhe de dobra de {RebarSheet.MarkOf((Rebar)doc.GetElement(heir))}, refaça na folha",
                    () => RebarBendingDetail.Create(doc, view, heir, 0, (RebarBendingDetailType)doc.GetElement(type), position, rotation));
            }
        }

        // A posição do detalhe é a de uma ponta: a barra que cresceu o deixaria fora do meio.
        doc.Regenerate();
        foreach (var (detail, center) in centers)
        {
            if (CenterOf(detail) is not { } now)
                continue;
            var normal = ((View)doc.GetElement(detail.OwnerViewId)).ViewDirection;
            var step = center - now - normal * (center - now).DotProduct(normal);
            if (step.GetLength() > 1e-4)
                RebarBendingDetail.SetPosition(detail, RebarBendingDetail.GetPosition(detail) + step);
        }

        foreach (var label in _labels)
        {
            // Na planta das lajes a etiqueta segue a barra; nas outras folhas fica junto do detalhe, que não anda.
            if (doc.GetElement(label.Id) is IndependentTag tag)
            {
                if (!label.Zone && !IsSlab(label.Rebar) && !tag.TagHeadPosition.IsAlmostEqualTo(label.Head))
                    tag.TagHeadPosition = label.Head;
            }
            else if (HeirOf(label.Rebar) is { } heir && doc.GetElement(heir) is Rebar bar)
            {
                if (label.Zone)
                {
                    _warnings.Add($"Folha: refaça a faixa de {RebarSheet.MarkOf(bar)}, que foi criada de novo.");
                    continue;
                }

                var view = (View)doc.GetElement(label.View);
                // Na planta das lajes, como a folha a deixou: por cima do concreto e uma barra só, que na nova é a do meio.
                if (IsSlab(heir))
                    bar.SetUnobscuredInView(view, true);
                if (label.Mode is { } mode && bar.CanApplyPresentationMode(view))
                    bar.SetPresentationMode(view, IsSlab(heir) ? RebarPresentationMode.Middle : mode);
                RebarSheet.Tag(doc, view, bar, label.Type, label.Head, label.Orientation, _warnings, label.Leader, IsSlab(heir) ? SlabSheet.Shown(bar, view) : 0);
            }
        }

        doc.Regenerate();
        foreach (var label in _labels.Where(l => l is { Shown: true, Zone: false } && !IsSlab(l.Rebar)))
        {
            if (doc.GetElement(label.Id) is IndependentTag tag && CenterOf(tag) is null)
                Reattach(tag, label);
        }
    }

    /// <summary>O corte deixou de mostrar a barra da etiqueta, que some com ela: passa para outra da mesma posição que apareça.</summary>
    private void Reattach(IndependentTag tag, SheetTag label)
    {
        var bar = (Rebar)doc.GetElement(label.Rebar);
        var mark = RebarSheet.MarkOf(bar);
        foreach (var other in Existing(doc, new HashSet<ElementId> { bar.GetHostId() }).Select(doc.GetElement).Cast<Rebar>().Where(r => r.Id != bar.Id && RebarSheet.MarkOf(r) == mark))
        {
            var moved = RebarSheet.Tag(doc, (View)doc.GetElement(label.View), other, label.Type, label.Head, label.Orientation, _warnings, label.Leader);
            doc.Regenerate();
            if (moved is not null && CenterOf(moved) is not null)
            {
                doc.Delete(tag.Id);
                return;
            }

            if (moved is not null)
                doc.Delete(moved.Id);
        }

        _warnings.Add($"Folha: o nome {mark} não aparece mais numa das vistas; etiquete a barra de novo.");
    }

    private XYZ? CenterOf(Element annotation)
    {
        using var box = annotation.get_BoundingBox((View)doc.GetElement(annotation.OwnerViewId));
        return box is null ? null : (box.Min + box.Max) / 2;
    }

    /// <summary>A barra que ficou no lugar da apagada; nula se a posição deixou de existir.</summary>
    private ElementId? HeirOf(ElementId rebar)
    {
        ElementId? heir = null;
        while (_heirs.TryGetValue(heir ?? rebar, out var next))
            heir = next;
        return heir;
    }

    private bool IsSlab(ElementId rebar) => doc.GetElement(rebar) is Rebar bar && doc.GetElement(bar.GetHostId()) is Floor floor && !ModelReader.IsFoundation(floor);

    /// <summary>
    /// O vergalhão da mesma posição e do mesmo jeito (estribo ou barra) mais perto do lugar pedido. Na laje a posição é do pavimento
    /// inteiro e muda com as outras: vale o mais perto na mesma direção.
    /// </summary>
    private static Rebar? Nearest(List<Rebar> old, RevitRebar r, bool anyMark)
    {
        if (!anyMark)
        {
            var same = old.Where(o => RebarSheet.MarkOf(o) == r.Mark && RebarSheet.IsTransverse(o) == r.Stirrup).ToList();
            // A forma só decide quando a peça mudou e levou todas para longe: no pilar ela muda milímetros de uma barra para a vizinha.
            return same.MinBy(o => Distance(o, r)) is { } near && Distance(near, r) < ModelReader.ToFeet(Tolerance) ? near
                : same.MinBy(o => 10 * Distance(o, r, shape: true) + Distance(o, r));
        }

        // O trecho mais comprido, como o do Revit: o último pode ser a perna.
        var (start, end) = LongestOf(r);
        var along = (ModelWriter.Feet(end) - ModelWriter.Feet(start)).Normalize();
        return old.Where(o =>
        {
            var longest = RebarSheet.Longest(o);
            return Math.Abs((longest.GetEndPoint(1) - longest.GetEndPoint(0)).Normalize().DotProduct(along)) > 0.99;
        }).MinBy(o => Distance(o, r));
    }

    /// <summary>Bitola, quantidade e espaçamento no vergalhão que já existe; as pontas ficam para <see cref="Hold"/>.</summary>
    private static bool Adjust(Rebar rebar, RevitRebar r, RebarBarType type)
    {
        try
        {
            if (rebar.GetTypeId() != type.Id)
                rebar.ChangeTypeId(type.Id);
            using var layout = rebar.GetShapeDrivenAccessor();
            var spacing = ModelReader.ToFeet(r.Spacing);
            // Antes de mudar: a barra da etiqueta pode deixar de existir e levá-la junto.
            var slab = rebar.Document.GetElement(rebar.GetHostId()) is Floor floor && !ModelReader.IsFoundation(floor);
            if (slab && r.Count != rebar.NumberOfBarPositions)
                SlabSheet.Retag(rebar, r.Count);
            if (r.Count == 1 && rebar.NumberOfBarPositions > 1)
                layout.SetLayoutAsSingle();
            else if (r.Count > 1 && (rebar.NumberOfBarPositions != r.Count || Math.Abs(rebar.MaxSpacing - spacing) > 1e-6))
                layout.SetLayoutAsNumberWithSpacing(r.Count, spacing, layout.BarsOnNormalSide, includeFirstBar: true, includeLastBar: true);
            // Se aumentou, só agora existe a barra do meio.
            if (slab)
            {
                // A etiqueta só anda com a barra dela depois de regenerar.
                rebar.Document.Regenerate();
                SlabSheet.Retag(rebar, r.Count);
            }

            Label(rebar, r);
            return true;
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return false;
        }
    }

    /// <summary>Leva cada barra do conjunto ao lugar dela, quando elas não ficam em passo igual; sem lugares no pacote, volta ao passo.</summary>
    private static void Spread(Rebar rebar, RevitRebar source)
    {
        using var layout = rebar.GetShapeDrivenAccessor();
        for (var i = 1; i < rebar.NumberOfBarPositions; i++)
        {
            var move = Transform.Identity;
            if (source.Places.Count > 0)
            {
                var step = layout.GetBarPositionTransform(i).Origin;
                var from = source.Points.Select(p => new RevitPoint(p.X + ModelReader.ToMeters(step.X), p.Y + ModelReader.ToMeters(step.Y), p.Z + ModelReader.ToMeters(step.Z))).ToList();
                var fit = RevitRebarFit.Between(from, source.Places[i - 1])!.Value.Move;
                static XYZ Axis(RevitPoint p) => new(p.X, p.Y, p.Z);
                (move.BasisX, move.BasisY, move.BasisZ, move.Origin) = (Axis(fit.X), Axis(fit.Y), Axis(fit.Z), ModelWriter.Feet(fit.Origin));
            }

            if (rebar.GetMovedBarTransform(i).AlmostEqual(move))
                continue;
            rebar.ResetMovedBarTransform(i);
            if (!move.IsIdentity)
                rebar.MoveBarInSet(i, move);
        }
    }

    /// <summary>Maior distância entre os vértices da primeira barra do conjunto e os do pacote, em pés.</summary>
    /// <param name="shape">Só a forma: as duas com o meio no mesmo ponto. Separa as esperas de canto, que dobram para lados diferentes.</param>
    private static double Distance(Rebar rebar, RevitRebar source, bool shape = false)
    {
        var curves = rebar.GetShapeDrivenAccessor().ComputeDrivingCurves();
        var wanted = source.Points.Select(ModelWriter.Feet).ToList();
        if (source.Radius > 0)
        {
            return curves.OfType<Arc>().FirstOrDefault() is { } arc
                ? Math.Max(arc.Center.DistanceTo(wanted[0]), Math.Abs(arc.Radius - ModelReader.ToFeet(source.Radius))) : double.MaxValue;
        }

        var here = curves.SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).ToList();
        if (shape)
        {
            var (a, b) = (RebarSheet.Middle(here), RebarSheet.Middle(wanted));
            (here, wanted) = (here.Select(p => p - a).ToList(), wanted.Select(p => p - b).ToList());
        }

        return Math.Max(wanted.Max(w => here.Min(w.DistanceTo)), here.Max(h => wanted.Min(h.DistanceTo)));
    }

    private static void Label(Rebar rebar, RevitRebar r)
    {
        BarNumbers.Set(rebar, r.Bar);
        // A etiqueta da viga lê a camada dos Comentários.
        rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(r.Layer > 0 ? $"({r.Layer}c)" : "");
        // A posição do Revit separa barras iguais espelhadas; a marca de tabela leva a do Reação.
        RebarMarks.Receive(rebar, r.Mark);
        if (rebar.Document.GetElement(rebar.GetHostId()) is Floor floor && !ModelReader.IsFoundation(floor))
            rebar.get_Parameter(BuiltInParameter.NUMBER_PARTITION_PARAM)?.Set(SlabSheet.Partition(floor, top: ModelWriter.Feet(LongestOf(r).From).Z > MiddleOf(floor)));
    }

    /// <summary>O trecho mais comprido, como o <see cref="RebarSheet.Longest"/> do vergalhão: a ponta pode ser a da perna, na outra face da laje.</summary>
    private static (RevitPoint From, RevitPoint To) LongestOf(RevitRebar r) => r.Points.Zip(r.Points.Skip(1)).MaxBy(p => p.First.DistanceTo(p.Second));

    /// <summary>Meia altura do piso, pelos parâmetros: logo depois de criado ele pode estar sem sólidos, e a conta se repete a cada barra.</summary>
    private static double MiddleOf(Floor floor) => ((Level)floor.Document.GetElement(floor.LevelId)).ProjectElevation
        + (floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM)?.AsDouble() ?? 0) - floor.FloorType.GetCompoundStructure().GetWidth() / 2;

    private Rebar? Create(RevitRebar r, Element host, string name, RebarBarType type, RebarHookType? hook)
    {
        var rebar = Create(r, host, name, type, hook, ownShape: false);
        if (rebar is null || r.Stirrup || r.Points.Count != 4 || host is not FamilyInstance { StructuralType: StructuralType.Beam }
            || Math.Abs(r.Points[0].DistanceTo(r.Points[1]) - r.Points[2].DistanceTo(r.Points[3])) < 0.001)
            return rebar;
        // A forma em U do projeto pode ter uma medida só para as duas pernas: a barra de pernas diferentes sai com elas iguais e fora do lugar.
        doc.Regenerate();
        if (Distance(rebar, r) < ModelReader.ToFeet(0.001))
            return rebar;
        doc.Delete(rebar.Id);
        return Create(r, host, name, type, hook, ownShape: true);
    }

    private Rebar? Create(RevitRebar r, Element host, string name, RebarBarType type, RebarHookType? hook, bool ownShape)
    {
        var points = r.Points.Select(ModelWriter.Feet).ToList();
        var direction = new XYZ(r.Direction.X, r.Direction.Y, r.Direction.Z).Normalize();
        // O Revit repete o conjunto ao longo da normal.
        var normal = r.Stirrup || r.Count > 1 ? direction : PlaneOf(points);
        var curves = Curves(r, points, direction);
        // O gancho dobra para dentro: à esquerda no polígono anti-horário visto da normal.
        var side = r.Stirrup && r.Radius == 0 && Turn(points, normal) < 0 ? RebarTerminationOrientation.Right : RebarTerminationOrientation.Left;
        using var ends = new BarTerminationsData(doc) { TerminationOrientationAtStart = side, TerminationOrientationAtEnd = side };
        if (hook is not null)
            (ends.HookTypeIdAtStart, ends.HookTypeIdAtEnd) = (hook.Id, hook.Id);
        var rebar = Rebar.CreateFromCurves(doc, r.Stirrup ? RebarStyle.StirrupTie : RebarStyle.Standard, type, host, normal, curves, ends,
            useExistingShapeIfPossible: !ownShape, createNewShape: true);
        if (rebar is null)
        {
            _warnings.Add($"Armadura {r.Mark} {name}: o Revit não aceitou a forma.");
            return null;
        }

        if (r.Count > 1)
            rebar.GetShapeDrivenAccessor().SetLayoutAsNumberWithSpacing(r.Count, ModelReader.ToFeet(r.Spacing), barsOnNormalSide: true, includeFirstBar: true, includeLastBar: true);
        Label(rebar, r);
        // Antes de regenerar: aí o Revit encosta cada trecho da barra do pilar ou da viga no cobrimento ou na barra vizinha, e ela sai até 70 mm do lugar (o estribo do pilar, 10 mm mais estreito).
        if (host is FamilyInstance { StructuralType: StructuralType.Column } || (!r.Stirrup && host is FamilyInstance { StructuralType: StructuralType.Beam }))
        {
            RebarSheet.Try(_warnings, $"Armadura {r.Mark} {name}, lugar da barra", () =>
            {
                using var manager = rebar.GetRebarConstraintsManager();
                manager.SetPreferredConstraintsToSurfaceForHandles(manager.GetAllHandles().Where(h => h.GetHandleType() != RebarHandleType.OutOfPlaneExtent).ToList());
            });
        }

        return rebar;
    }

    /// <summary>
    /// Prende a posição de cada barra ao longo da peça na face de ponta mais próxima. Sozinho, o Revit encosta as pontas no
    /// estribo vizinho: a barra sai do lugar e encurta quando os estribos mudam.
    /// </summary>
    /// <param name="already">As barras já foram presas quando criadas: só se mexe na que saiu do lugar.</param>
    private void Hold(RebarHost target, List<(RevitRebar Source, Rebar Rebar)> created, bool already = false)
    {
        var axes = target.Axes;
        if (axes.Count == 0 && created.Select(c => c.Source).FirstOrDefault(r => r.Stirrup) is { } stirrup)
            axes = [new XYZ(stirrup.Direction.X, stirrup.Direction.Y, stirrup.Direction.Z).Normalize()];
        if (axes.Count == 0 || created.Count == 0)
            return;
        doc.Regenerate();
        var failed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var ((source, rebar), axis) in created.SelectMany(c => axes.Select(a => (c, a))))
        {
            if (already && Reach(rebar, axis) is var (now, end) && Reach(source, axis) is var (first, last) && Math.Max(Math.Abs(now - first), Math.Abs(end - last)) < 1e-5)
                continue;
            try
            {
                using var manager = rebar.GetRebarConstraintsManager();
                // O fim do conjunto sai da quantidade e do espaçamento.
                foreach (var handle in manager.GetAllHandles().Where(h => h.GetHandleType() != RebarHandleType.OutOfPlaneExtent
                    && h.GetHandleSurface() is Plane plane && Math.Abs(plane.Normal.DotProduct(axis)) > 0.999))
                {
                    var face = manager.GetConstraintCandidatesForHandle(handle, target.Element!.Id).Where(c => c.IsFixedDistanceToHostFace())
                        .MinBy(c => Math.Abs(c.GetDistanceToTargetHostFace()));
                    if (face is null)
                    {
                        failed.Add(source.Mark);
                        continue;
                    }

                    var (low, high) = Reach(rebar, axis);
                    var (from, to) = Reach(source, axis);
                    var at = ((Plane)handle.GetHandleSurface()).Origin.DotProduct(axis);
                    manager.SetPreferredConstraint(face);
                    handle.Move(axis * (Math.Abs(at - low) <= Math.Abs(at - high) ? from - low : to - high));
                }
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                failed.Add($"{source.Mark} ({e.Message})");
            }
        }

        if (failed.Count > 0)
            _warnings.Add($"Armadura {target.Name}: o Revit não prendeu a posição de {string.Join(", ", failed)}.");
        _held.RemoveAll(h => created.Exists(c => c.Rebar.Id == h.Rebar.Id));
        _held.AddRange(created.SelectMany(c => axes.Select(a => (target.Name, c.Source, c.Rebar, a))));
    }

    /// <summary>Do começo ao fim da barra (a primeira do conjunto) na direção, pela linha de eixo sem as dobras.</summary>
    private static (double Low, double High) Reach(Rebar rebar, XYZ axis)
    {
        var at = rebar.GetShapeDrivenAccessor().ComputeDrivingCurves().SelectMany(c => c.Tessellate()).Select(p => p.DotProduct(axis)).ToList();
        return (at.Min(), at.Max());
    }

    private static (double Low, double High) Reach(RevitRebar rebar, XYZ axis)
    {
        var at = rebar.Points.Select(p => ModelWriter.Feet(p).DotProduct(axis)).ToList();
        return (at.Min(), at.Max());
    }

    private static List<Curve> Curves(RevitRebar r, List<XYZ> points, XYZ normal)
    {
        if (r.Radius > 0)
        {
            var x = Perpendicular(normal);
            var (y, radius) = (normal.CrossProduct(x), ModelReader.ToFeet(r.Radius));
            return [Arc.Create(points[0], radius, 0, Math.PI, x, y), Arc.Create(points[0], radius, Math.PI, 2 * Math.PI, x, y)];
        }

        var ends = r.Stirrup && points.Count > 2 ? points.Skip(1).Append(points[0]) : points.Skip(1);
        return points.Zip(ends, (a, b) => (Curve)Line.CreateBound(a, b)).ToList();
    }

    private static double Turn(List<XYZ> points, XYZ normal)
    {
        var area = XYZ.Zero;
        for (var i = 1; i < points.Count - 1; i++)
            area += (points[i] - points[0]).CrossProduct(points[i + 1] - points[0]);
        return area.DotProduct(normal);
    }

    /// <summary>Normal do plano da barra: a da primeira dobra ou, na barra reta, qualquer perpendicular.</summary>
    private static XYZ PlaneOf(List<XYZ> points)
    {
        var first = points[1] - points[0];
        for (var i = 1; i + 1 < points.Count; i++)
        {
            if (first.Normalize().CrossProduct((points[i + 1] - points[i]).Normalize()) is var n && n.GetLength() > 1e-3)
                return n.Normalize();
        }

        return Perpendicular(first);
    }

    private static XYZ Perpendicular(XYZ v)
    {
        var d = v.Normalize();
        return d.CrossProduct(Math.Abs(d.Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX).Normalize();
    }
}
