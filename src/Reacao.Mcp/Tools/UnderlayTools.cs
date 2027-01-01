using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reacao.Editor.Scene;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Underlays;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Leitura da máscara DWG/DXF do modelo (formato 10, ADR 0038) para o assistente lançar sobre a planta (ADR 0095).
/// Só leitura: as coordenadas saem em metros do modelo, com a escala, a base e a origem que o usuário ajustou na
/// máscara. O assistente usa esses pontos em operações por coordenadas, que passam pela aprovação na tela.
/// </summary>
[McpServerToolType]
public sealed class UnderlayTools
{
    /// <summary>Limite padrão de linhas e de textos devolvidos por chamada.</summary>
    internal const int DefaultLimit = 2000;

    [McpServerTool(Name = "reacao_ler_mascara", ReadOnly = true, Idempotent = true)]
    [Description("Lê a máscara do modelo (a planta de fundo: DWG, DXF, PDF vetorial ou IFC de arquitetura, este cortado por pavimento com camadas \"pavimento · classe\"). Sem camadas: só o resumo de cada máscara e de cada camada (quantas linhas e textos). " +
        "Com camadas (\"*\" para todas): as linhas e os textos dessas camadas, em metros do modelo (x, y; a cota z é a da máscara), opcionalmente só dentro de uma região. " +
        "Também devolve os contornos fechados (pilares, furos, mesmo encostados em outras linhas da camada, e salas de paredes que se cruzam; os menores primeiro) com forma, centro e medidas, para lançar pilar no centro sem deduzir. " +
        "Use os pontos em acrescentar_barra, definir_apoio etc.; a proposta continua passando pela aprovação na tela. Diga ao usuário de qual camada vieram os pontos.")]
    public static IReadOnlyList<UnderlayInfo> ReadUnderlay(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Camadas a devolver em detalhe; vazio = só o resumo; \"*\" = todas as visíveis")] string[]? camadas = null,
        [Description("Região [xmin, ymin, xmax, ymax] em m do modelo; vazio = a máscara inteira")] double[]? regiao = null,
        [Description("Número da máscara (1, 2, ...); vazio = todas")] int? mascara = null,
        [Description("Máximo de linhas e de textos devolvidos")] int limite = DefaultLimit)
    {
        var (document, _, file) = ReadTools.OpenWithFile(path);
        if (document.Underlays.Count == 0)
            throw new McpException("O modelo não tem máscara DWG. Importe a planta pela aba Arquivo do aplicativo (Máscara DWG).");
        if (mascara is { } m && (m < 1 || m > document.Underlays.Count))
            throw new McpException($"O modelo tem {document.Underlays.Count} máscara(s); não há a de número {m}.");
        if (regiao is not null && (regiao.Length != 4 || regiao.Any(v => !double.IsFinite(v)) || regiao[0] > regiao[2] || regiao[1] > regiao[3]))
            throw new McpException("A região precisa ser [xmin, ymin, xmax, ymax], com xmin ≤ xmax e ymin ≤ ymax.");
        if (limite < 1)
            throw new McpException("O limite precisa ser positivo.");

        var folder = file is null ? null : Path.GetDirectoryName(file);
        return document.Underlays
            .Select((model, i) => (Model: model, Number: i + 1))
            .Where(x => mascara is null || x.Number == mascara)
            .Select(x => Read(Underlay.FromModel(x.Number, x.Model, Load(x.Model.Path, folder)), camadas, regiao, limite))
            .ToList();
    }

    [McpServerTool(Name = "reacao_propor_estrutura_ifc", Destructive = false, Idempotent = false)]
    [Description("Propõe pilares, vigas, lajes e o apoio na base pela planta do IFC de arquitetura importado como máscara, como o botão Propor estrutura da tela: " +
        "pilares nos cantos e encontros das paredes e onde o vão passaria do vão máximo (5 m), vigas pelos eixos das paredes (a de concreto com a largura da parede, de 12 cm até a da seção), lajes nos panos fechados. " +
        "Em concreto sem seções dadas, cada peça sai pré-dimensionada pelo programa (vigas pelo vão, pilares pela área de influência e pavimentos acima, lajes pelos vãos), com a viga embutida sobre portas e janelas; em aço ou com seções dadas ficam as seções fixas. " +
        "Cada item leva o pavimento e o tipo (pilar, viga, laje, apoio), para o usuário aprovar por pavimento e por tipo. " +
        "Os pontos saem do IFC, não do assistente. A proposta aparece na tela e o usuário aprova item por item; nada entra antes. " +
        "O material é do usuário (concreto ou aco): pergunte se ele não disse. Seções de partida: concreto Ret 20x40 e Ret 15x40 em C25, aço W 360 x 32,9 e W 360 x 44,6 em ASTM A572 Grau 50, laje maciça de 12 cm em C25; " +
        "o usuário pode dar outras, e o dimensionamento confere depois. Repasse os avisos da resposta (pilar que desce sem nada embaixo, pano que não fecha).")]
    public static IfcStructureReply ProposeFromIfc(
        McpServer server,
        [Description("O pedido do usuário, mostrado na tela junto da diferença")] string justificativa,
        [Description("concreto ou aco, como o usuário disse")] string? material,
        [Description("Pavimentos do IFC a usar (nomes como em reacao_ler_mascara); vazio = todos")] string[]? pavimentos = null,
        [Description("Seção dos pilares; vazio = a de partida")] string? secaoPilar = null,
        [Description("Seção das vigas; vazio = a de partida")] string? secaoViga = null,
        [Description("Apoio na base dos pilares mais baixos: engaste ou rotula")] string apoio = "engaste",
        [Description("Maior vão entre pilares sobre o mesmo eixo, em m (1 a 20; 5 se o usuário não disse)")] double vaoMaximo = 5,
        [Description("false para não propor as lajes (só pilares e vigas)")] bool lajes = true)
    {
        var (document, _, file) = ReadTools.OpenWithFile(null);
        var plan = IfcStructure(document, file, material, pavimentos, secaoPilar, secaoViga, apoio, vaoMaximo, lajes);
        var r = ProposalTools.Send(new ChannelRequest("propor", server.ClientInfo?.Name ?? "assistente", justificativa, [.. plan.Ops],
            Etiquetas: [.. plan.Items.Select(i => (IReadOnlyList<string>)[i.Storey, i.Kind])]));
        var choice = plan.Choice;
        return new IfcStructureReply(r.Id!, r.Situacao!, plan.Layout.Columns.Count, plan.Layout.Beams.Count, lajes ? plan.Layout.Slabs.Count : 0,
            plan.PreSized ? $"pré-dimensionadas pelo programa em {choice.Material} (vigas pelo vão, pilares pela área de influência, lajes pelos vãos)"
                : $"pilares {choice.Column}, vigas {choice.Beam} em {choice.Material}, lajes de {choice.SlabThickness * 100:0} cm em {choice.SlabMaterial}",
            [.. plan.Layout.Warnings, .. plan.Sizing],
            "A proposta está pendente: o usuário aprova ou recusa cada item na tela, por pavimento e por tipo. Consulte com reacao_situacao_proposta.");
    }

    [McpServerTool(Name = "reacao_propor_cargas_paredes", Destructive = false, Idempotent = false)]
    [Description("Propõe o peso das paredes do IFC de arquitetura importado como máscara nas vigas e nas lajes que já estão no modelo, como o botão Propor carga das paredes da tela: " +
        "cada parede (espessura e altura do IFC, até a face de baixo da viga de cima) desce para a viga embaixo dela ou, sem viga, para a laje, como carga em linha, no caso permanente \"Paredes\". " +
        "O peso por m² é da NBR 6120 (Tabelas 2 e 3), pelo material de cada tipo de parede, nunca do assistente. Sem materiais, o programa parte do nome do tipo e, sem pista, de bloco cerâmico de vedação: diga ao usuário o material de cada tipo e pergunte se confere. " +
        "Propor de novo troca as cargas do nível, sem somar. A proposta aparece na tela, uma operação por nível, e nada entra sem o usuário aprovar.")]
    public static WallLoadsReply ProposeWallLoads(
        McpServer server,
        [Description("O pedido do usuário, mostrado na tela junto da diferença")] string justificativa,
        [Description("Pavimentos do IFC (nomes como em reacao_ler_mascara); vazio = os das máscaras ligadas")] string[]? pavimentos = null,
        [Description("Material por tipo de parede, {tipo do IFC: material}, com os nomes devolvidos em Materiais; \"nenhum\" deixa o tipo de fora")] Dictionary<string, string>? materiais = null,
        [Description("Revestimento por face incluído na espessura do IFC, em cm: 0, 1 ou 2")] int revestimento = 2,
        [Description("true para descontar portas e janelas do peso")] bool descontarAberturas = false)
    {
        var (document, _, file) = ReadTools.OpenWithFile(null);
        var (ops, levels, types, warnings) = WallLoads(document, file, pavimentos, materiais, revestimento, descontarAberturas);
        var r = ProposalTools.Send(new ChannelRequest("propor", server.ClientInfo?.Name ?? "assistente", justificativa, [.. ops],
            Etiquetas: [.. levels.Select(s => (IReadOnlyList<string>)[s, "cargas de parede"])]));
        return new WallLoadsReply(r.Id!, r.Situacao!, ops.Sum(o => o.Vigas.Count), ops.Sum(o => o.Lajes.Count), types,
            [.. IfcWallLoads.Materials.Select(m => m.Id)], warnings,
            "A proposta está pendente: o usuário aprova ou recusa cada nível na tela. Consulte com reacao_situacao_proposta.");
    }

    [McpServerTool(Name = "reacao_interferencia_arquitetura", ReadOnly = true, Idempotent = true)]
    [Description("Confere os pilares e as vigas do modelo com as portas, janelas e paredes retas do IFC de arquitetura importado como máscara, como o botão Conferir interferência da tela. Só leitura. " +
        "Tipos: viga_no_vao (quanto desce no vão), pilar_no_vao (quanto ocupa da largura), viga_baixa (altura livre, em m, fora das paredes), pilar_fora_das_paredes, pilar_saliente e viga_saliente (quanto passam da face da parede). " +
        "Escadas, forros e instalações do IFC não entram: diga isso ao usuário, com os avisos da resposta.")]
    public static InterferenceReply CheckArchitecture(
        [Description(ReadTools.PathHelp)] string? path = null,
        [Description("Pavimentos do IFC (nomes como em reacao_ler_mascara); vazio = os das máscaras ligadas")] string[]? pavimentos = null,
        [Description("Folga em m, abaixo da qual a sobreposição não conta")] double folga = ArchitectureInterference.DefaultTolerance,
        [Description("Altura livre mínima sob viga fora de parede, em m")] double alturaLivre = ArchitectureInterference.DefaultHeadroom)
    {
        if (!(folga is >= 0 and <= 0.5) || !(alturaLivre is >= 0 and <= 10))
            throw new McpException("Use folga de 0 a 0,5 m e altura livre de 0 a 10 m.");
        var (document, _, file) = ReadTools.OpenWithFile(path);
        var (ifc, plan) = Architecture(document, file, pavimentos);
        var (shown, place) = IfcWallLoads.Masks(plan, document.Underlays.Where(u => u.Path == ifc));
        var storeys = pavimentos is { Length: > 0 } ? pavimentos : shown;
        var (items, warnings) = ArchitectureInterference.Find(document, plan, storeys, place, folga, alturaLivre);
        return new InterferenceReply([.. storeys], [.. items.Select(i => new InterferenceInfo(i.Kind switch
        {
            InterferenceKind.BeamInOpening => "viga_no_vao",
            InterferenceKind.ColumnInOpening => "pilar_no_vao",
            InterferenceKind.LowBeam => "viga_baixa",
            InterferenceKind.ColumnOutsideWalls => "pilar_fora_das_paredes",
            InterferenceKind.ColumnProud => "pilar_saliente",
            _ => "viga_saliente",
        }, i.Member, i.Name, i.Storey, Math.Round(i.Size, 3), [Math.Round(i.At.X, 3), Math.Round(i.At.Y, 3), Math.Round(i.At.Z, 3)]))], warnings);
    }

    /// <summary>As cargas das paredes do IFC do modelo, como a tela monta; recusa com o que perguntar.</summary>
    internal static (IReadOnlyList<WallLoadsOp> Ops, IReadOnlyList<string> Levels, IReadOnlyList<WallTypeInfo> Types, IReadOnlyList<string> Warnings) WallLoads(
        ModelDocument document, string? file, string[]? storeys = null, IReadOnlyDictionary<string, string>? materials = null, int coating = 2, bool openings = false)
    {
        if (coating is < 0 or > 2)
            throw new McpException($"Revestimento {coating} cm: a tabela da NBR 6120 tem 0, 1 ou 2 cm por face.");
        var (ifc, plan) = Architecture(document, file, storeys);
        var (shown, place) = IfcWallLoads.Masks(plan, document.Underlays.Where(u => u.Path == ifc));
        var wanted = storeys is { Length: > 0 } ? storeys : shown;
        var groups = plan.Walls.Where(w => wanted.Contains(w.Storey)).GroupBy(IfcWallLoads.TypeOf).ToList();
        if (materials?.Keys.FirstOrDefault(k => !groups.Any(g => g.Key == k)) is { } missing)
            throw new McpException($"Tipo de parede \"{missing}\" não está no IFC. Os que existem: {string.Join(", ", groups.Select(g => g.Key))}.");
        var chosen = groups.ToDictionary(g => g.Key, g => materials?.GetValueOrDefault(g.Key) is not { } name ? IfcWallLoads.Default(g.First())
            : ProposalNames.Plain(name) == "nenhum" ? null
            : IfcWallLoads.Materials.FirstOrDefault(m => ProposalNames.Plain(m.Id) == ProposalNames.Plain(name))
                ?? throw new McpException($"Material \"{name}\" desconhecido. Use: nenhum, {string.Join(", ", IfcWallLoads.Materials.Select(m => m.Id))}."));
        var (ops, levels, warnings) = IfcWallLoads.Build(document, plan, new(w => chosen[IfcWallLoads.TypeOf(w)], coating, openings), wanted, place);
        if (ops.Count == 0)
            throw new McpException("Nada a propor: as paredes do IFC não têm viga nem laje do modelo embaixo, ou o caso \"Paredes\" já está com estas cargas. "
                + string.Join(" ", warnings));
        return (ops, levels, [.. groups.Select(g => new WallTypeInfo(g.Key, g.Count(), Math.Round(g.First().Thickness, 3), chosen[g.Key]?.Id ?? "nenhum",
            Math.Round(chosen[g.Key]?.Weight(g.First().Thickness, coating).Weight ?? 0, 2)))], warnings);
    }

    /// <summary>O último IFC de máscara do modelo (o caminho gravado) e a planta dele.</summary>
    private static (string Path, Reacao.Interop.Ifc.IfcPlan Plan) Architecture(ModelDocument document, string? file, string[]? storeys)
    {
        var ifc = document.Underlays.LastOrDefault(u => Path.GetExtension(u.Path).Equals(".ifc", StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException("O modelo não tem IFC de arquitetura como máscara. Peça ao usuário para importá-lo pela aba Arquivo (Máscara), como uma planta DWG.");
        var plan = Reacao.Interop.Ifc.IfcPlanCut.Read(File.ReadAllText(Find(ifc.Path, file is null ? null : Path.GetDirectoryName(file))));
        if (storeys is { Length: > 0 } && storeys.FirstOrDefault(n => !plan.Storeys.Any(x => x.Name == n)) is { } missing)
            throw new McpException($"Pavimento \"{missing}\" não está no IFC. Os que existem: {string.Join(", ", plan.Storeys.Select(x => x.Name))}.");
        return (ifc.Path, plan);
    }

    /// <summary>As operações da proposta pela planta IFC do modelo, como a tela monta; recusa com o que perguntar.</summary>
    internal static IfcStructurePlan IfcStructure(ModelDocument document, string? file, string? material, string[]? storeys, string? column,
        string? beam, string support, double maxSpan = 5, bool slabs = true)
    {
        if (!(maxSpan is >= 1 and <= 20))
            throw new McpException($"Vão máximo {maxSpan} m: use de 1 a 20 m, como na tela.");
        var start = ProposalNames.Plain(material ?? "") switch
        {
            "concreto" or "concretoarmado" => IfcStructureChoice.Concrete,
            "aco" or "metalica" or "estruturametalica" => IfcStructureChoice.Steel,
            "" => throw new McpException("Falta o material da estrutura: pergunte ao usuário se é concreto ou aço."),
            _ => throw new McpException($"Material \"{material}\" desconhecido: use concreto ou aco. Se não for claro, pergunte ao usuário."),
        };
        var (_, plan) = Architecture(document, file, storeys);
        if (ProposalNames.Plain(support) is not ("engaste" or "rotula"))
            throw new McpException($"Apoio \"{support}\" desconhecido: use engaste ou rotula.");
        var choice = start with { Column = string.IsNullOrWhiteSpace(column) ? start.Column : column, Beam = string.IsNullOrWhiteSpace(beam) ? start.Beam : beam };
        // Como a tela: concreto sem seções dadas sai pré-dimensionado, com a viga embutida sobre portas e janelas.
        var preSize = start == IfcStructureChoice.Concrete && string.IsNullOrWhiteSpace(column) && string.IsNullOrWhiteSpace(beam);
        var layout = IfcStructureProposal.Layout(half => Reacao.Interop.Ifc.IfcStructureLayout.Propose(plan, maxSpan: maxSpan,
            storeys: storeys is { Length: > 0 } ? storeys : null, spanFor: preSize ? IfcStructureProposal.SpanFor : null, jambHalf: half), preSize, choice.Material);
        var sizing = new List<string>();
        var (ops, items) = IfcStructureProposal.Build(document, layout, choice, preSize, slabs, ProposalNames.Plain(support), sizing);
        if (layout.Columns.Count == 0 || ops.Count == 0)
            throw new McpException("A planta IFC não deu pilares: confira se o IFC tem paredes (IfcWall) nos pavimentos pedidos. Diga isso ao usuário.");
        return new IfcStructurePlan(ops, layout, choice, items, sizing, preSize);
    }

    private static string Find(string path, string? projectFolder) =>
        File.Exists(path) ? path
        : projectFolder is not null && File.Exists(Path.Combine(projectFolder, Path.GetFileName(path))) ? Path.Combine(projectFolder, Path.GetFileName(path))
        : throw new McpException($"O desenho da máscara não foi encontrado: {path}. Ponha o arquivo na pasta do projeto ou reimporte a máscara.");

    /// <summary>Abre o desenho como o aplicativo: o caminho gravado ou, se ele não existe, o mesmo nome na pasta do projeto.</summary>
    internal static DwgDrawing Load(string path, string? projectFolder)
    {
        var found = Find(path, projectFolder);
        try
        {
            if (!Path.GetExtension(found).Equals(".ifc", StringComparison.OrdinalIgnoreCase))
                return DwgDrawing.Read(found);
            // IFC de arquitetura como máscara: a planta cortada por pavimento, camadas "pavimento · classe", como na tela.
            var plan = Reacao.Interop.Ifc.IfcPlanCut.Read(File.ReadAllText(found));
            return new DwgDrawing(Path.GetFileNameWithoutExtension(found),
                plan.Lines.Select(l => new DwgLine(new Vec2(l.X1, l.Y1), new Vec2(l.X2, l.Y2), l.Layer, l.Color)).ToList(), 1);
        }
        catch (Exception e) when (e is not McpException)
        {
            throw new McpException($"Não foi possível ler o desenho {found}: {e.Message}");
        }
    }

    internal static UnderlayInfo Read(Underlay u, string[]? layers, double[]? region, int limit)
    {
        var summary = u.Drawing.Layers.Select(l => new LayerInfo(l,
            u.Drawing.Segments.Count(s => s.Layer == l), u.Drawing.Texts.Count(t => t.Layer == l), u.HiddenLayers.Contains(l))).ToList();
        var info = new UnderlayInfo(u.Id, u.Path, u.Scale, [u.Origin.X, u.Origin.Y, u.Origin.Z], u.Visible, summary);
        if (layers is null || layers.Length == 0)
            return info;

        // "*" = as camadas visíveis; uma camada oculta só entra se for pedida pelo nome.
        var all = layers.Contains("*");
        bool Wanted(string layer) => layers.Contains(layer, StringComparer.OrdinalIgnoreCase) || (all && !u.HiddenLayers.Contains(layer));
        bool InRegion(Vec3 p) => region is null || (p.X >= region[0] && p.X <= region[2] && p.Y >= region[1] && p.Y <= region[3]);

        var lines = u.Drawing.Segments.Where(s => Wanted(s.Layer))
            .Select(s => (s.Layer, A: u.World(s.A), B: u.World(s.B)))
            .Where(s => region is null || Overlaps(s.A, s.B, region))
            .Select(s => new SegmentInfo(s.Layer, R(s.A.X), R(s.A.Y), R(s.B.X), R(s.B.Y)))
            .ToList();
        var texts = u.Drawing.Texts.Where(t => Wanted(t.Layer))
            .Select(t => (t, At: u.World(t.At)))
            .Where(x => InRegion(x.At))
            .Select(x => new TextInfo(x.t.Layer, R(x.At.X), R(x.At.Y), x.t.Value))
            .ToList();

        var contours = Contours(u.Drawing.Segments.Where(s => Wanted(s.Layer)))
            .OrderBy(c => c.Width * c.Height) // pilares e furos antes das salas e dos vãos entre eixos, se o limite cortar
            .Select(c => (c, At: u.World(c.Center)))
            .Where(x => InRegion(x.At))
            .Select(x => new ContourInfo(x.c.Layer, x.c.Shape, R(x.At.X), R(x.At.Y), R(x.c.Width * u.Scale), R(x.c.Height * u.Scale),
                x.c.Diameter is { } dm ? R(dm * u.Scale) : null))
            .ToList();

        string? warning = null;
        if (lines.Count > limit || texts.Count > limit || contours.Count > limit)
            warning = $"Devolvidas {Math.Min(lines.Count, limit)} de {lines.Count} linhas, {Math.Min(texts.Count, limit)} de {texts.Count} textos e " +
                $"{Math.Min(contours.Count, limit)} de {contours.Count} contornos. Peça menos camadas ou uma região menor para ver o resto.";
        return info with
        {
            Linhas = lines.Take(limit).ToList(), Textos = texts.Take(limit).ToList(), Contornos = contours.Take(limit).ToList(), Aviso = warning,
        };
    }

    /// <summary>Contorno fechado no desenho: forma, centro (unidades do desenho), largura e altura em X e Y, diâmetro do círculo.</summary>
    internal readonly record struct Contour(string Layer, string Shape, Vec2 Center, double Width, double Height, double? Diameter);

    /// <summary>
    /// Contornos fechados de cada camada (pilar, furo, círculo): as faces internas do desenho, com as linhas unidas pelas
    /// pontas coincidentes, depois de cortar as linhas onde se cruzam ou onde uma termina no meio da outra. Cada face é percorrida virando sempre para a próxima linha no sentido horário em cada ponto
    /// (faces de um grafo plano), então o contorno que encosta numa parede ou num eixo da mesma camada também sai; a
    /// linha solta que só encosta fica fora. Centro pelo centroide de área (fórmula do polígono).
    /// </summary>
    internal static IEnumerable<Contour> Contours(IEnumerable<DwgLine> segments)
    {
        foreach (var layer in segments.GroupBy(s => s.Layer))
        {
            var lines = layer.ToList();
            var whole = Faces(lines.Select(l => (l.A, l.B))).ToList();
            // Faces das linhas cortadas nos cruzamentos só entram fora das faces inteiras: a linha da parede que atravessa
            // o pilar não parte o pilar em dois, e as salas de paredes que se cruzam passam a fechar.
            var cut = Faces(Split(lines)).Where(f => !whole.Any(w => Inside(InnerPoint(f), w)));
            foreach (var loop in whole.Concat(cut))
                if (Describe(layer.Key, loop) is { } c)
                    yield return c;
        }
    }

    /// <summary>Faces internas simples do grafo plano das linhas, anti-horárias.</summary>
    private static IEnumerable<List<Vec2>> Faces(IEnumerable<(Vec2 A, Vec2 B)> segments)
    {
        // Pontas iguais vêm da mesma entidade (polilinha, círculo), com os mesmos números: arredondar só tira o ruído.
        static (double, double) Key(Vec2 p) => (Math.Round(p.X, 6), Math.Round(p.Y, 6));
        var points = new Dictionary<(double, double), Vec2>();
        var next = new Dictionary<(double, double), List<(double, double)>>();
        foreach (var s in segments)
        {
            var (a, b) = (Key(s.A), Key(s.B));
            if (a == b || (next.TryGetValue(a, out var known) && known.Contains(b)))
                continue;
            points[a] = s.A;
            points[b] = s.B;
            (next.TryGetValue(a, out var la) ? la : next[a] = []).Add(b);
            (next.TryGetValue(b, out var lb) ? lb : next[b] = []).Add(a);
        }

        double Angle((double, double) from, (double, double) to) => Math.Atan2(to.Item2 - from.Item2, to.Item1 - from.Item1);
        foreach (var (k, list) in next)
            list.Sort((x, y) => Angle(k, x).CompareTo(Angle(k, y)));

        var used = new HashSet<((double, double), (double, double))>();
        foreach (var (start, list) in next)
        {
            foreach (var first in list)
            {
                if (!used.Add((start, first)))
                    continue;
                var face = new List<(double, double)> { start };
                var (prev, at) = (start, first);
                while (at != start && face.Count <= next.Count)
                {
                    face.Add(at);
                    // Próxima linha: a primeira no sentido horário a partir da que chegou (anterior na ordem por ângulo).
                    var around = next[at];
                    var to = around[(around.IndexOf(prev) - 1 + around.Count) % around.Count];
                    if (!used.Add((at, to)))
                        break;
                    (prev, at) = (at, to);
                }

                // Face interna fechada e simples: anti-horária (a externa sai horária) e sem passar duas vezes no mesmo ponto.
                if (at != start || face.Count < 3 || face.Distinct().Count() != face.Count)
                    continue;
                var loop = face.Select(f => points[f]).ToList();
                if (SignedArea(loop) > 0)
                    yield return loop;
            }
        }
    }

    // Ponto dentro da face (o centroide de uma face em L cai fora): centro do triângulo de um canto convexo que fique dentro.
    private static Vec2 InnerPoint(List<Vec2> v)
    {
        for (var i = 0; i < v.Count; i++)
        {
            var (a, b, c) = (v[(i + v.Count - 1) % v.Count], v[i], v[(i + 1) % v.Count]);
            var p = new Vec2((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3);
            if (Inside(p, v))
                return p;
        }

        return v[0];
    }

    // Ponto no polígono pelo número de cruzamentos de um raio em +X.
    private static bool Inside(Vec2 p, List<Vec2> v)
    {
        var inside = false;
        for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
            if ((v[i].Y > p.Y) != (v[j].Y > p.Y) && p.X < (v[j].X - v[i].X) * (p.Y - v[i].Y) / (v[j].Y - v[i].Y) + v[i].X)
                inside = !inside;
        return inside;
    }



    /// <summary>
    /// Corta cada linha nos pontos onde cruza outra da mesma camada ou onde outra termina no seu meio (encontro em T), para
    /// que paredes que se cruzam e o pilar desenhado sobre a linha da parede fechem faces. No T, o corte usa a ponta da
    /// outra linha, para as chaves baterem. Linhas paralelas e sobrepostas não são cortadas.
    /// </summary>
    private static IEnumerable<(Vec2 A, Vec2 B)> Split(IReadOnlyList<DwgLine> lines)
    {
        static double Cross(Vec2 a, Vec2 b) => a.X * b.Y - a.Y * b.X;
        const double Eps = 1e-9;
        var cuts = lines.Select(_ => new List<(double T, Vec2 P)>()).ToArray();
        // Varredura em X: só testa pares cujos intervalos em X se sobrepõem.
        var order = Enumerable.Range(0, lines.Count).OrderBy(i => Math.Min(lines[i].A.X, lines[i].B.X)).ToArray();
        for (var oi = 0; oi < order.Length; oi++)
        {
            var i = order[oi];
            var (p, r) = (lines[i].A, lines[i].B - lines[i].A);
            var maxX = Math.Max(lines[i].A.X, lines[i].B.X);
            for (var oj = oi + 1; oj < order.Length; oj++)
            {
                var j = order[oj];
                if (Math.Min(lines[j].A.X, lines[j].B.X) > maxX + Eps)
                    break;
                var (q, d) = (lines[j].A, lines[j].B - lines[j].A);
                var den = Cross(r, d);
                if (Math.Abs(den) <= Eps * Math.Sqrt(Vec2.Dot(r, r) * Vec2.Dot(d, d)))
                    continue;
                var t = Cross(q - p, d) / den;
                var u = Cross(q - p, r) / den;
                if (t < -Eps || t > 1 + Eps || u < -Eps || u > 1 + Eps)
                    continue;
                bool Inside(double v) => v > Eps && v < 1 - Eps;
                Vec2 At(double v, DwgLine l, Vec2 x) => v <= Eps ? l.A : v >= 1 - Eps ? l.B : x;
                var x = p + r * t;
                if (Inside(t))
                    cuts[i].Add((t, At(u, lines[j], x)));
                if (Inside(u))
                    cuts[j].Add((u, At(t, lines[i], x)));
            }
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var from = lines[i].A;
            foreach (var (_, at) in cuts[i].OrderBy(c => c.T))
            {
                yield return (from, at);
                from = at;
            }

            yield return (from, lines[i].B);
        }
    }

    private static double SignedArea(List<Vec2> v) =>
        Enumerable.Range(0, v.Count).Sum(i => v[i].X * v[(i + 1) % v.Count].Y - v[(i + 1) % v.Count].X * v[i].Y) / 2;

    private static Contour? Describe(string layer, List<Vec2> v)
    {
        double area = 0, cx = 0, cy = 0;
        for (var i = 0; i < v.Count; i++)
        {
            var (p, q) = (v[i], v[(i + 1) % v.Count]);
            var cross = p.X * q.Y - q.X * p.Y;
            area += cross;
            cx += (p.X + q.X) * cross;
            cy += (p.Y + q.Y) * cross;
        }

        area /= 2;
        if (Math.Abs(area) < 1e-12)
            return null;
        var center = new Vec2(cx / (6 * area), cy / (6 * area));
        double w = v.Max(p => p.X) - v.Min(p => p.X), h = v.Max(p => p.Y) - v.Min(p => p.Y);
        var radii = v.Select(p => Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y))).ToList();
        if (v.Count >= 12 && radii.Max() - radii.Min() <= 0.01 * radii.Average())
            return new Contour(layer, "circulo", center, w, h, 2 * radii.Average());
        var shape = v.Count == 4 && Math.Abs(Math.Abs(area) - w * h) <= 1e-3 * w * h ? "retangulo" : "poligono";
        return new Contour(layer, shape, center, w, h, null);
    }

    // Retângulo envolvente da linha cruza a região: barato e não perde linha que atravessa a região sem ponta dentro.
    private static bool Overlaps(Vec3 a, Vec3 b, double[] r) =>
        Math.Max(a.X, b.X) >= r[0] && Math.Min(a.X, b.X) <= r[2] && Math.Max(a.Y, b.Y) >= r[1] && Math.Min(a.Y, b.Y) <= r[3];

    // Décimo de milímetro: abaixo da tolerância de união de nós, e a saída fica curta.
    private static double R(double v) => Math.Round(v, 4);
}

/// <summary>Uma máscara: arquivo, transformação, camadas e, se pedidas, as linhas e os textos em m do modelo.</summary>
public sealed record UnderlayInfo(int Mascara, string Arquivo, double Escala, double[] Origem, bool Visivel, IReadOnlyList<LayerInfo> Camadas,
    IReadOnlyList<SegmentInfo>? Linhas = null, IReadOnlyList<TextInfo>? Textos = null, string? Aviso = null,
    IReadOnlyList<ContourInfo>? Contornos = null);

/// <summary>
/// Contorno fechado (pilar, furo): forma (retangulo, circulo, poligono), centro em m do modelo, largura e altura
/// em X e Y (m) e, no círculo, o diâmetro (m). Medidas da planta pela escala da máscara: geometria, não cálculo.
/// </summary>
public sealed record ContourInfo(string Camada, string Forma, double X, double Y, double Largura, double Altura, double? Diametro);

/// <summary>Uma camada do desenho e o que ela tem.</summary>
public sealed record LayerInfo(string Nome, int Linhas, int Textos, bool Oculta);

/// <summary>Linha do desenho em m do modelo (z é a cota da máscara).</summary>
public sealed record SegmentInfo(string Camada, double X1, double Y1, double X2, double Y2);

/// <summary>Texto do desenho no ponto de inserção, em m do modelo.</summary>
public sealed record TextInfo(string Camada, double X, double Y, string Texto);

/// <summary>Resposta de <c>reacao_propor_estrutura_ifc</c>: a proposta pendente, o que ela traz e os avisos da planta.</summary>
/// <summary>A proposta pela planta IFC: operações, o lançamento, as seções de partida, pavimento e tipo de cada operação e os avisos do pré-dimensionamento.</summary>
internal sealed record IfcStructurePlan(IReadOnlyList<ProposalOperation> Ops, Reacao.Interop.Ifc.IfcStructureLayout Layout, IfcStructureChoice Choice,
    IReadOnlyList<(string Storey, string Kind)> Items, IReadOnlyList<string> Sizing, bool PreSized);

/// <summary>Resposta de <c>reacao_interferencia_arquitetura</c>: pavimentos conferidos, interferências (as de porta e janela primeiro) e o que ficou de fora.</summary>
public sealed record InterferenceReply(IReadOnlyList<string> Pavimentos, IReadOnlyList<InterferenceInfo> Interferencias, IReadOnlyList<string> Avisos);

/// <summary>Uma interferência: tipo, barra, nome na planta, pavimento, medida (m) e ponto do modelo (m).</summary>
public sealed record InterferenceInfo(string Tipo, int Barra, string Nome, string Pavimento, double Medida, double[] Ponto);

/// <summary>Resposta de <c>reacao_propor_cargas_paredes</c>: a proposta pendente, o material usado em cada tipo de parede e os que existem.</summary>
public sealed record WallLoadsReply(string Id, string Situacao, int TrechosEmVigas, int TrechosEmLajes, IReadOnlyList<WallTypeInfo> Tipos,
    IReadOnlyList<string> Materiais, IReadOnlyList<string> Avisos, string Aviso);

/// <summary>Tipo de parede do IFC: quantas, espessura (m), material e peso por área de parede (kN/m²).</summary>
public sealed record WallTypeInfo(string Tipo, int Paredes, double Espessura, string Material, double Peso);

public sealed record IfcStructureReply(string Id, string Situacao, int Pilares, int Vigas, int Lajes, string Secoes, IReadOnlyList<string> Avisos, string Aviso);
