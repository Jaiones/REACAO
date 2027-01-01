using Reacao.Catalogs.Slabs;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Define o tipo da laje <c>Laje</c> (formato 19, ADR 0132 e 0243): <c>Sistema</c> macica, nervurada, trelicada, vigota,
/// vigota_protendida, alveolar, steel_deck, protendida ou pre_laje. Medidas em m; <c>Direcao</c> [x, y, z] no plano da laje nos
/// tipos de uma direção e na pré-laje (<c>EntreEixo</c> = distância entre treliças). Os nomes vêm do catálogo de lajes (<see cref="SlabCatalog"/>): cubeta ou bloco em <c>Enchimento</c>;
/// treliça, vigota, painel alveolar ou chapa em <c>Produto</c>. Na nervurada com cubeta, o entre-eixo e a nervura média
/// saem do catálogo pela altura da fôrma (altura total menos a mesa); no painel alveolar, o peso e a inércia por metro.
/// Na treliçada e na vigota, <c>Biapoiada</c> (formato 54, ADR 00200) põe a vigota biapoiada entre as vigas, como o Eberick
/// calcula e como ela é lançada; vazio = biapoiada (escolha do coordenador, 26/12). Contínua pede armadura negativa no apoio.
/// Nada é calculado aqui: os números são do usuário ou do catálogo.
/// </summary>
public sealed record SlabSystemOp(int Laje, string Sistema, double[]? Direcao = null, bool DuasDirecoes = false, double? EntreEixo = null,
    double? LarguraNervura = null, double? AlturaTotal = null, double? Capa = null, string? Enchimento = null, string? Produto = null,
    bool Colaborante = true, double? Faixa = null, bool? Biapoiada = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (plate, system) = Build(d);
        return [new ProposalChange($"laje {Laje}, tipo", Text(plate.System), Text(system))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (_, system) = Build(d);
        return new EditCommand("edit.setSlabSystem", doc => doc with { Plates = doc.Plates.SetItem(Laje, doc.Plates[Laje] with { System = system }) }, Laje);
    }

    /// <summary>O tipo montado e conferido contra a laje (catálogo copiado), para quem edita fora do assistente (inspetor).</summary>
    public SlabSystem ToSystem(ModelDocument d) => Build(d).System;

    private (Plate Plate, SlabSystem System) Build(ModelDocument d)
    {
        if (!d.Plates.TryGetValue(Laje, out var plate))
            throw new ProposalException($"A laje {Laje} não existe.");
        if (plate.Kind != PlateKind.Slab)
            throw new ProposalException($"A placa {Laje} é parede: o tipo de laje só vale na laje.");
        Finite("Laje", [.. Direcao ?? [], EntreEixo ?? 0, LarguraNervura ?? 0, AlturaTotal ?? 0, Capa ?? 0, Faixa ?? 0]);
        if (Direcao is not (null or { Length: 3 }))
            throw new ProposalException("A direção é [x, y, z].");
        // Entre-eixo, nervura, altura e capa em m: acima disto é cm.
        Small("Entre-eixo", EntreEixo ?? 0, 2, "cm");
        Small("Largura da nervura", LarguraNervura ?? 0, 1, "cm");
        Small("Altura total", AlturaTotal ?? 0, 2, "cm");
        Small("Capa", Capa ?? 0, 0.5, "cm");

        var type = Plain(Sistema).Replace(' ', '_') switch
        {
            "macica" => SlabType.Solid,
            "nervurada" => SlabType.Ribbed,
            "trelicada" => SlabType.Lattice,
            "vigota" => SlabType.PrecastJoist,
            "vigota_protendida" => SlabType.PrestressedJoist,
            "alveolar" => SlabType.HollowCore,
            "steel_deck" or "steeldeck" => SlabType.SteelDeck,
            "protendida" => SlabType.PostTensioned,
            "pre_laje" or "pre-laje" => SlabType.PrecastPlank,
            _ => throw new ProposalException(
                $"Sistema \"{Sistema}\" desconhecido: use macica, nervurada, trelicada, vigota, vigota_protendida, alveolar, steel_deck, protendida ou pre_laje."),
        };
        var catalog = SlabCatalog.Embedded;
        var system = new SlabSystem(type)
        {
            Direction = Direcao is { } v ? new Vector3(v[0], v[1], v[2]) : null,
            TwoWay = DuasDirecoes,
            RibSpacing = EntreEixo,
            RibWidth = LarguraNervura,
            TotalHeight = AlturaTotal,
            Topping = Capa,
            Filler = Enchimento is null ? null : Designation(catalog.Find(Enchimento), Enchimento),
            Product = Produto,
            Composite = type == SlabType.SteelDeck && Colaborante,
            StripWidth = Faixa,
            PinnedRibs = type is SlabType.Lattice or SlabType.PrecastJoist && Biapoiada != false,
        };

        switch (type)
        {
            case SlabType.Ribbed when Enchimento is not null:
                if (catalog.Find(Enchimento) is not RibForm form)
                    throw new ProposalException($"\"{Enchimento}\" não é cubeta do catálogo de lajes.");
                if (AlturaTotal is not { } h || Capa is not { } t)
                    throw new ProposalException("Na nervurada com cubeta, informe a altura total e a mesa: a altura da fôrma é a diferença.");
                var height = form.At((h - t) * 1000)
                    ?? throw new ProposalException($"A cubeta {form.Designation} não tem altura de {F((h - t) * 1000)} mm ({string.Join(", ", form.Heights.Select(x => F(x.Height)))} mm).");
                system = system with
                {
                    RibSpacing = EntreEixo ?? form.RibSpacing / 1000,
                    RibWidth = LarguraNervura ?? height.RibMean / 1000,
                    TwoWay = DuasDirecoes || form.Bidirectional,
                };
                break;
            case SlabType.Lattice or SlabType.PrecastPlank:
                system = system with { Product = Catalog<LatticeGirder>(catalog, Produto, "treliça").Designation };
                break;
            case SlabType.PrecastJoist:
                system = system with { Product = Catalog<PrecastJoist>(catalog, Produto, "vigota").Designation };
                break;
            case SlabType.HollowCore:
                var panel = Catalog<HollowCorePanel>(catalog, Produto, "painel alveolar");
                system = system with
                {
                    Product = panel.Designation,
                    SelfWeight = panel.SelfWeight,
                    InertiaPerMeter = panel.Inertia is { } i ? i * 1e-8 : null, // cm⁴/m → m⁴/m
                };
                break;
            case SlabType.SteelDeck:
                var deck = Catalog<SteelDeck>(catalog, Produto, "chapa de steel deck");
                // A chapa mais fina, a mesma que a verificação adota (SlabChecks.SteelDeck). Sem a geometria no catálogo os
                // dois ficam vazios, e o cálculo trata a laje como maciça e avisa.
                var stiffness = deck.Thicknesses.Count > 0 && Capa is { } topping
                    ? DeckSlabStiffness.Of(deck, deck.Thicknesses.Min(), topping, plate.Material.ElasticModulus, plate.Material.UnitWeight) : null;
                system = system with { Product = deck.Designation, InertiaPerMeter = stiffness?.Inertia, SelfWeight = stiffness?.WeightWithoutTopping };
                break;
        }

        var errors = (plate with { System = system }).Validate();
        if (errors.Count > 0)
            throw new ProposalException(errors[0]);
        return (plate, system);
    }

    private static T Catalog<T>(SlabCatalog catalog, string? name, string what) where T : class =>
        catalog.Find(name ?? "") as T ?? throw new ProposalException(
            $"{(name is null ? $"Falta o nome da {what}" : $"\"{name}\" não é {what} do catálogo de lajes")} (o catálogo está em docs/catalogos.md).");

    private static string Designation(object? item, string name) => item switch
    {
        FillerBlock f => f.Designation,
        RibForm r => r.Designation,
        _ => throw new ProposalException($"\"{name}\" não é cubeta nem bloco de enchimento do catálogo de lajes."),
    };

    private static string Text(SlabSystem? s)
    {
        if (s is null || s.Type == SlabType.Solid)
            return "maciça";
        var name = s.Type switch
        {
            SlabType.Ribbed => "nervurada",
            SlabType.Lattice => "treliçada",
            SlabType.PrecastJoist => "vigota",
            SlabType.PrestressedJoist => "vigota protendida",
            SlabType.HollowCore => "alveolar",
            SlabType.SteelDeck => s.Composite ? "steel deck colaborante" : "steel deck (fôrma perdida)",
            SlabType.PrecastPlank => "pré-laje",
            _ => "protendida",
        };
        var parts = new List<string> { s.TwoWay ? name + " em duas direções" : name };
        if (s.Type is SlabType.Lattice or SlabType.PrecastJoist)
            parts.Add(s.PinnedRibs ? "vigota biapoiada" : "vigota contínua");
        if (s.Direction is { } d)
            parts.Add($"direção ({F(d.X)}; {F(d.Y)}; {F(d.Z)})");
        if (s.Product is { } p)
            parts.Add(p);
        if (s.Filler is { } f)
            parts.Add(f);
        if (s.RibSpacing is { } e)
            parts.Add($"entre-eixo {F(e * 1000)} mm");
        if (s.RibWidth is { } b)
            parts.Add($"nervura {F(b * 1000)} mm");
        if (s.TotalHeight is { } h)
            parts.Add($"altura {F(h * 1000)} mm");
        if (s.Topping is { } t)
            parts.Add($"capa {F(t * 1000)} mm");
        if (s.SelfWeight is { } w)
            parts.Add($"peso {F(w)} kN/m²");
        return string.Join("; ", parts);
    }
}

/// <summary>
/// Cabo de pós-tração numa laje (formato 35): traçado em planta no plano da laje (m), excentricidade em cada ponto (m,
/// positiva para o lado da normal), força no macaco (kN), caso que recebe as cargas equivalentes, área total (m²), perdas
/// (atrito μ, ondulação k em 1/m, cravação em m, encurtamento elástico e perdas progressivas como fração), aderência e grau.
/// Os números são do projeto do usuário; as cargas equivalentes e as verificações saem do Motor e do Concreto. Cabo de
/// mesmo nome na laje é trocado.
/// </summary>
public sealed record SlabTendonOp(int Laje, string Nome, IReadOnlyList<double[]> Tracado, IReadOnlyList<double> Excentricidades, double Forca, string Caso,
    double? Area = null, double Atrito = 0, double Ondulacao = 0, double Cravacao = 0, double EncurtamentoElastico = 0, double PerdasProgressivas = 0,
    bool DuasPontas = false, bool Aderente = false, string Grau = "parcial", double? Fptk = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (plate, t) = Build(d);
        var old = plate.Tendons?.FirstOrDefault(x => x.Name == Nome);
        return [new ProposalChange($"laje {Laje}, cabo {Nome}", old is null ? "—" : "trocado",
            $"{Tracado.Count} pontos, P = {F(Forca)} kN no caso {t.LoadCase}" + (Area is { } a ? $", A_p = {F(a * 1e4)} cm²" : "") +
            $", {(Aderente ? "aderente" : "engraxado")}, protensão {Grau}")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (plate, t) = Build(d);
        var next = plate with { Tendons = [.. (plate.Tendons ?? []).Where(x => x.Name != Nome), t] };
        return new EditCommand("edit.setPlate", doc => doc with { Plates = doc.Plates.SetItem(Laje, next) }, Laje);
    }

    private (Plate Plate, SlabTendon Tendon) Build(ModelDocument d)
    {
        if (!d.Plates.TryGetValue(Laje, out var plate))
            throw new ProposalException($"A laje {Laje} não existe.");
        var c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, Caso, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\". Crie antes com acrescentar_caso.");
        if (Tracado is null || Tracado.Any(p => p is not { Length: 3 }) || Excentricidades is null || Excentricidades.Count != Tracado.Count)
            throw new ProposalException("Cada ponto do traçado é [x, y, z] em m, com uma excentricidade por ponto.");
        Finite("Cabo", [.. Tracado.SelectMany(p => p), .. Excentricidades, Forca, Area ?? 0, Atrito, Ondulacao, Cravacao, EncurtamentoElastico, PerdasProgressivas, Fptk ?? 0]);
        var level = Grau?.Trim().ToLowerInvariant() switch
        {
            "completa" => PrestressLevel.Complete,
            "limitada" => PrestressLevel.Limited,
            "parcial" => PrestressLevel.Partial,
            _ => throw new ProposalException($"Grau de protensão \"{Grau}\" desconhecido: use completa, limitada ou parcial."),
        };
        var t = new SlabTendon(Nome, [.. Tracado.Select(p => new Vector3(p[0], p[1], p[2]))], [.. Excentricidades], Forca, c.Name)
        {
            Area = Area, Friction = Atrito, Wobble = Ondulacao, AnchorSlip = Cravacao, ElasticShortening = EncurtamentoElastico,
            LongTermLosses = PerdasProgressivas, BothEnds = DuasPontas, Bonded = Aderente, Prestressing = level, Fptk = Fptk * 1000,
        };
        var errors = (plate with { Tendons = [.. (plate.Tendons ?? []).Where(x => x.Name != Nome), t] }).Validate();
        return errors.Count > 0 ? throw new ProposalException(errors[0]) : (plate, t);
    }
}
