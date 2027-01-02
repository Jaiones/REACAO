using Reacao.Catalogs.Slabs;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Tipo da laje no inspetor (formato 19, ADR 0132): tipo, produto do catálogo de lajes, altura total, capa e direção,
/// para uma ou várias lajes num passo do desfazer. A montagem e a cópia do catálogo (entre-eixo e nervura da cubeta,
/// peso e inércia do painel alveolar) são as da proposta do assistente (<see cref="SlabSystemOp"/>).
/// </summary>
public sealed partial class PropertiesPaneViewModel
{
    private static readonly Dictionary<SlabType, string> SlabTypeNames = new()
    {
        [SlabType.Ribbed] = "nervurada",
        [SlabType.Lattice] = "trelicada",
        [SlabType.PrecastJoist] = "vigota",
        [SlabType.PrestressedJoist] = "vigota_protendida",
        [SlabType.HollowCore] = "alveolar",
        [SlabType.SteelDeck] = "steel_deck",
        [SlabType.PostTensioned] = "protendida",
        [SlabType.PrecastPlank] = "pre_laje",
    };

    private static IReadOnlyList<string> SlabProducts(SlabType type)
    {
        var c = SlabCatalog.Embedded;
        return type switch
        {
            SlabType.Ribbed => [.. c.RibForms.Select(f => f.Designation)],
            SlabType.Lattice or SlabType.PrecastPlank => [.. c.LatticeGirders.Select(g => g.Designation)],
            SlabType.PrecastJoist or SlabType.PrestressedJoist => [.. c.PrecastJoists.Select(j => j.Designation)],
            SlabType.HollowCore => [.. c.HollowCorePanels.Select(p => p.Designation)],
            SlabType.SteelDeck => [.. c.SteelDecks.Select(s => s.Designation)],
            _ => [],
        };
    }

    /// <summary>Valores iniciais de um tipo novo: primeiro produto do catálogo, capa de 5 cm e direção X.</summary>
    private SlabSystemOp DefaultSlabOp(int id, SlabType type)
    {
        // Nervuras, vigotas e chapas vencem o menor vão em planta (era sempre X: a casa com vãos de 4 × 3,5 m saía com as
        // vigotas no de 4 m).
        var outline = _document.Plates[id].Outline;
        var (spanX, spanY) = (outline.Max(v => v.X) - outline.Min(v => v.X), outline.Max(v => v.Y) - outline.Min(v => v.Y));
        double[] direction = spanY < spanX ? [0, 1, 0] : [1, 0, 0];
        var product = SlabProducts(type).FirstOrDefault();
        double? total = null;
        if (type == SlabType.Ribbed && SlabCatalog.Embedded.RibForms.FirstOrDefault() is { } form)
            total = form.Heights[0].Height / 1000 + 0.05;
        var ribbed = type == SlabType.Ribbed;
        // Treliçada e vigota sem entre-eixo, nervura e altura não eram verificadas ("Faltam o entre-eixo...") e a tela não tinha
        // onde informar: nascem com 42 cm de entre-eixo, nervura de 10 cm e a altura da treliça mais a capa, editáveis.
        double? spacing = type == SlabType.PrecastPlank ? 0.50 : null, rib = null;
        if (type is SlabType.Lattice or SlabType.PrecastJoist)
        {
            spacing = 0.42;
            rib = 0.10;
            // shortcut: altura total ≥ ℓ/25 do menor vão é prática de pré-dimensionamento, não item de norma; a verificação
            // confere. Com a primeira treliça (8 cm) a laje de 3,5 a 4 m da casa dava 51 mm de flecha contra 16 mm.
            var need = Math.Min(spanX, spanY) / 25 - 0.05;
            var trusses = SlabCatalog.Embedded.LatticeGirders;
            var truss = type == SlabType.Lattice && trusses.Count > 0
                ? trusses.Where(g => g.Height / 1000 >= need - 1e-9).OrderBy(g => g.Height).FirstOrDefault() ?? trusses.MaxBy(g => g.Height)
                : null;
            if (truss is not null)
                product = truss.Designation;
            total = (truss?.Height / 1000 ?? 0.08) + 0.05;
        }

        return new SlabSystemOp(id, SlabTypeNames[type], Direcao: direction, EntreEixo: spacing, LarguraNervura: rib, AlturaTotal: total,
            Capa: type == SlabType.PostTensioned ? null : 0.05, Enchimento: ribbed ? product : null, Produto: ribbed ? null : product);
    }

    /// <summary>A proposta equivalente ao tipo gravado, para mudar um campo e remontar.</summary>
    private static SlabSystemOp SlabOpOf(int id, SlabSystem s) =>
        new(id, SlabTypeNames[s.Type], s.Direction is { } v ? [v.X, v.Y, v.Z] : null, s.TwoWay,
            s.Type == SlabType.Ribbed && s.Filler is not null ? null : s.RibSpacing,
            s.Type == SlabType.Ribbed && s.Filler is not null ? null : s.RibWidth,
            s.TotalHeight, s.Topping, s.Filler, s.Product, s.Composite || s.Type != SlabType.SteelDeck, s.StripWidth, s.PinnedRibs);

    private string? _slabError;

    /// <summary>Erro de uma escolha (a lista não tem onde mostrar): remonta o inspetor com o aviso logo abaixo do tipo.</summary>
    private void Message(string? error)
    {
        if (error is null)
            return;
        _slabError = error;
        Show(_selection, _document);
    }

    private string? SetSlabSystems(IReadOnlyCollection<int> ids, Func<int, SlabSystem?, SlabSystemOp?> change)
    {
        var systems = new Dictionary<int, SlabSystem?>();
        foreach (var id in ids)
        {
            try
            {
                var old = _document.Plates[id].System;
                var made = change(id, old)?.ToSystem(_document);
                // A proposta não tem as armaduras da laje mista (formato 51): mudar a capa ou o produto não as apaga.
                systems[id] = made is not null && old is not null && old.Type == made.Type
                    ? made with { NegativeRebar = old.NegativeRebar, NegativeCover = old.NegativeCover, TransverseRebar = old.TransverseRebar }
                    : made;
            }
            catch (ProposalException e)
            {
                return e.Message;
            }
        }

        var edit = new EditCommand("edit.setSlabSystem", d => d with
        {
            Plates = systems.Aggregate(d.Plates, (p, s) => p.SetItem(s.Key, p[s.Key] with { System = s.Value })),
        }, ids.Count);
        return Run(edit) ? null : _l["properties.error.number"];
    }

    /// <summary>
    /// Armaduras da laje mista (formato 51, ADR 0275) direto no tipo gravado: negativa sobre os apoios e transversal em
    /// cm²/m, cobrimento da negativa em cm; vazio = não informada (a verificação do momento negativo fica pendente).
    /// </summary>
    private void AddCompositeRebarFields(IReadOnlyCollection<int> ids, IReadOnlyList<SlabSystem> systems)
    {
        string Text(double? v, double scale) => v is { } x ? (x * scale).ToString("0.##", _l.Culture) : "";
        Func<string, string?> Set(double scale, Func<SlabSystem, double?, SlabSystem> with) => text =>
        {
            double? value = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                if (Number(text, out var v) is { } error)
                    return error;
                if (!(v > 0))
                    return _l["properties.error.number"];
                value = v / scale;
            }

            var edit = new EditCommand("edit.setSlabSystem", d => d with
            {
                Plates = ids.Aggregate(d.Plates, (p, id) => p.SetItem(id, p[id] with { System = with(p[id].System!, value) })),
            }, ids.Count);
            return Run(edit) ? null : _l["properties.error.number"];
        };
        Fields.Add(new TextField(_l["plate.negativeRebar"], Common(systems, s => Text(s.NegativeRebar, 1e4)) ?? "", Many,
            Set(1e4, (s, v) => s with { NegativeRebar = v }), "cm²/m"));
        Fields.Add(new TextField(_l["plate.negativeCover"], Common(systems, s => Text(s.NegativeCover, 100)) ?? "", Many,
            Set(100, (s, v) => s with { NegativeCover = v }), "cm"));
        Fields.Add(new TextField(_l["plate.transverseRebar"], Common(systems, s => Text(s.TransverseRebar, 1e4)) ?? "", Many,
            Set(1e4, (s, v) => s with { TransverseRebar = v }), "cm²/m"));
    }

    private void AddSlabSystemFields(IReadOnlyCollection<int> ids, IReadOnlyList<Plate> plates)
    {
        if (plates.Any(p => p.Kind != PlateKind.Slab))
            return;
        var types = plates.Select(p => p.System?.Type ?? SlabType.Solid).Distinct().ToList();
        var type = types.Count == 1 ? types[0] : (SlabType?)null;
        Fields.Add(new ChoiceField(_l["plate.slabType"],
            Enum.GetValues<SlabType>().Select(k => new Choice<object>(_l["plate.slabType." + k], k)), type, v =>
            {
                if (v is SlabType k)
                    Message(SetSlabSystems(ids, (id, s) => k == SlabType.Solid ? null : s?.Type == k ? SlabOpOf(id, s) : DefaultSlabOp(id, k)));
            }, Many));
        if (_slabError is { } message)
        {
            Fields.Add(new ReadOnlyField(_l["plate.slabError"], message));
            _slabError = null;
        }

        if (type is null or SlabType.Solid || plates.Any(p => p.System is null))
            return;

        var systems = plates.Select(p => p.System!).ToList();
        string? Edit(Func<SlabSystemOp, SlabSystemOp> f) => SetSlabSystems(ids, (id, s) => f(SlabOpOf(id, s!)));
        var products = SlabProducts(type.Value);
        if (products.Count > 0)
        {
            var ribbed = type == SlabType.Ribbed;
            var current = Common(systems, s => (ribbed ? s.Filler : s.Product) ?? "");
            Fields.Add(new ChoiceField(_l[ribbed ? "plate.slabFiller" : "plate.slabProduct"], products.Select(n => new Choice<object>(n, n)), current,
                v => Message(Edit(o => ribbed ? o with { Enchimento = (string)v } : o with { Produto = (string)v })), Many));
        }

        if (type is SlabType.Lattice or SlabType.PrecastJoist)
        {
            // Pelo material: o peso sai do volume entre as nervuras. A designação gravada é a da altura mais próxima.
            string? Material(SlabSystem s) => s.Filler is { } f && SlabCatalog.Embedded.Find(f) is FillerBlock b ? b.Material : null;
            string Block(SlabSystemOp o, string material) => SlabCatalog.Embedded.FillerBlocks.Where(b => b.Material == material)
                .MinBy(b => (Math.Abs(b.Height / 1000 - ((o.AlturaTotal ?? 0) - (o.Capa ?? 0))), Math.Abs(b.Width / 1000 - ((o.EntreEixo ?? 0) - (o.LarguraNervura ?? 0)))))!.Designation;
            Fields.Add(new ChoiceField(_l["plate.slabBlock"],
                new[] { ("", "plate.slabBlock.none"), ("ceramico", "plate.slabBlock.ceramic"), ("EPS", "plate.slabBlock.eps") }.Select(x => new Choice<object>(x.Item1, _l[x.Item2])),
                Common(systems, s => Material(s) ?? ""), v => Message(Edit(o => o with { Enchimento = (string)v is { Length: > 0 } m ? Block(o, m) : null })), Many));
        }

        string Cm(double? v) => v is { } x ? (x * 100).ToString("0.#", _l.Culture) : "";
        Func<string, string?> Length(Func<SlabSystemOp, double, SlabSystemOp> set) => text =>
            Number(text, out var cm) is { } error ? error : !(cm > 0) ? _l["properties.error.number"] : Edit(o => set(o, cm / 100));
        if (type is SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist)
            Fields.Add(new TextField(_l["plate.slabTotal"], Common(systems, s => Cm(s.TotalHeight)) ?? "", Many,
                Length((o, v) => o with { AlturaTotal = v }), "cm"));
        if (type is SlabType.Lattice or SlabType.PrecastJoist)
        {
            Fields.Add(new TextField(_l["plate.slabSpacing"], Common(systems, s => Cm(s.RibSpacing)) ?? "", Many,
                Length((o, v) => o with { EntreEixo = v }), "cm"));
            Fields.Add(new TextField(_l["plate.slabRib"], Common(systems, s => Cm(s.RibWidth)) ?? "", Many,
                Length((o, v) => o with { LarguraNervura = v }), "cm"));
        }
        if (type != SlabType.PostTensioned)
            Fields.Add(new TextField(_l["plate.slabTopping"], Common(systems, s => Cm(s.Topping)) ?? "", Many,
                Length((o, v) => o with { Capa = v }), "cm"));
        if (type == SlabType.PrecastPlank)
            Fields.Add(new TextField(_l["plate.slabLatticeSpacing"], Common(systems, s => Cm(s.RibSpacing)) ?? "", Many,
                Length((o, v) => o with { EntreEixo = v }), "cm"));
        if (type == SlabType.PostTensioned)
        {
            AddTendonFields(ids, plates);
            return;
        }

        if (type == SlabType.SteelDeck && systems.All(s => s.Composite))
            AddCompositeRebarFields(ids, systems);

        // Vigota biapoiada (formato 54) ou contínua sobre as vigas; a contínua pede armadura negativa no apoio.
        if (type is SlabType.Lattice or SlabType.PrecastJoist)
        {
            var pinned = Common(systems, s => s.PinnedRibs ? "pinned" : "continuous");
            Fields.Add(new ChoiceField(_l["plate.ribSupport"], [new(_l["plate.ribSupport.pinned"], "pinned"), new(_l["plate.ribSupport.continuous"], "continuous")],
                pinned, v => Message(Edit(o => o with { Biapoiada = (string)v == "pinned" })), Many));
            if (pinned == "continuous")
                Fields.Add(new ReadOnlyField("", _l["plate.ribSupport.continuousHint"]));
        }

        // Direção global X ou Y (laje horizontal); nervurada e treliçada também em duas direções.
        var directions = new List<Choice<object>> { new(_l["plate.slabDirection.x"], "x"), new(_l["plate.slabDirection.y"], "y") };
        if (type is SlabType.Ribbed or SlabType.Lattice)
            directions.Add(new(_l["plate.slabDirection.both"], "xy"));
        var now = Common(systems, s => s.TwoWay ? "xy" : s.Direction is { } d && Math.Abs(d.Y) > Math.Abs(d.X) ? "y" : "x");
        Fields.Add(new ChoiceField(_l["plate.slabDirection"], directions, now, v => Message(Edit(o => (string)v switch
        {
            "xy" => o with { DuasDirecoes = true },
            "y" => o with { DuasDirecoes = false, Direcao = [0, 1, 0] },
            _ => o with { DuasDirecoes = false, Direcao = [1, 0, 0] },
        })), Many));
    }
}
