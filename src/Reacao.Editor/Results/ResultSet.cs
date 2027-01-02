using System.Collections.Immutable;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Stability;
using Reacao.Core.Diagnostics;
using Reacao.Core.Preprocessing;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Editor.Document;
using Reacao.OpenSees;
using Reacao.Solver;

namespace Reacao.Editor.Results;

/// <summary>De onde vem um estado de resultados.</summary>
public enum ResultKind
{
    Case,
    Combination,
    Envelope,

    /// <summary>Modo de vibração (análise modal): só a forma do modo, sem esforços.</summary>
    Mode,

    /// <summary>Modo de flambagem: o fator de carga crítica e a forma.</summary>
    Buckling,

    /// <summary>Caso sísmico por espectro de resposta (7.2c), calculado com a modal: máximos prováveis, sem sinal.</summary>
    Seismic,
}

/// <summary>Dados de um modo (vibração ou flambagem) para o rótulo na tela.</summary>
/// <param name="Value">Frequência (Hz) do modo de vibração ou fator λ da flambagem.</param>
/// <param name="Period">Período (s) do modo de vibração.</param>
/// <param name="MassRatio">Fração da massa mobilizada em X, Y e Z (modal).</param>
public sealed record ModeInfo(int Number, double Value, double? Period = null, IReadOnlyList<double>? MassRatio = null);

/// <summary>Um estado mostrado na tela: um caso, uma combinação ou a envoltória das combinações.</summary>
public sealed record ResultState(string Name, ResultKind Kind, IResultState? State, ResultEnvelope? Envelope = null)
{
    /// <summary>Número e valor do modo (modal e flambagem); nulo nos casos e combinações.</summary>
    public ModeInfo? Mode { get; init; }

    public bool IsEnvelope => Kind == ResultKind.Envelope;

    /// <summary>
    /// Barras do documento divididas só no cálculo (malha das lajes, ADR 0036): número → trechos do modelo de análise,
    /// com o intervalo em metros ao longo da barra do documento. Vazio quando nenhuma barra foi dividida.
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>> Pieces { get; init; } = new Dictionary<int, IReadOnlyList<PieceSpan>>();

    /// <summary>Barra do modelo de análise e posição nela (m) para a posição <paramref name="x"/> (m) da barra do documento.</summary>
    public (int Member, double X) Locate(int memberId, double x)
    {
        // Com imperfeição geométrica a barra calculada é um pouco mais curta ou mais longa que a do documento.
        double Within(int id, double at) => State?.MemberLength(id) is { } length ? Math.Min(at, length) : at;
        if (!Pieces.TryGetValue(memberId, out var spans))
            return (memberId, Within(memberId, x));
        var span = spans.FirstOrDefault(p => x <= p.To + 1e-9) ?? spans[^1];
        return (span.Member, Within(span.Member, Math.Clamp(x - span.From, 0, span.To - span.From)));
    }

    /// <summary>Mudanças de carregamento (m) na barra do documento, juntando as dos trechos e as divisas entre eles.</summary>
    public IEnumerable<double> LoadBreakpoints(int memberId)
    {
        IEnumerable<double> Of(int id) => Envelope?.LoadBreakpoints(id) ?? State?.LoadBreakpoints(id) ?? [];
        return Pieces.TryGetValue(memberId, out var spans)
            ? spans.SelectMany(p => Of(p.Member).Select(b => p.From + b).Append(p.From)).Skip(1)
            : Of(memberId);
    }
}

/// <summary>Trecho do modelo de análise de uma barra do documento: o número no cálculo e o intervalo (m) na barra.</summary>
public sealed record PieceSpan(int Member, double From, double To);

public enum MessageSeverity
{
    Error,
    Warning,
    Note,

    /// <summary>Verificação que passou (lista da varredura do Verificar, ADR 0027).</summary>
    Ok,
}

/// <summary>Mensagem da verificação ou do cálculo, com os elementos a que se refere (para selecionar na tela).</summary>
public sealed record ResultMessage(MessageSeverity Severity, string Code, string Text, IReadOnlyList<EntityRef> Entities);

/// <summary>Andamento do cálculo: estados prontos, total e o nome do que está sendo resolvido.</summary>
public readonly record struct AnalysisProgress(int Done, int Total, string Current);

/// <summary>
/// Resultados de um cálculo (roteiro v0.2, item 7): os estados (casos, combinações e envoltória) e as mensagens.
/// Guarda a versão do documento calculado, para a tela saber quando ficaram desatualizados.
/// </summary>
public sealed class ResultSet
{
    public ResultSet(long version, StructuralModel? model, IReadOnlyList<ResultState> states, IReadOnlyList<ResultMessage> messages,
        EngineInfo? engine = null)
    {
        Version = version;
        Model = model;
        var pieces = model is null ? null : AnalysisRunner.PiecesOf(model);
        States = pieces is null ? states : states.Select(x => x with { Pieces = pieces }).ToList();
        Messages = pieces is null ? messages : [.. messages.Select(m => WholeMembers(m, pieces))];
        Engine = engine ?? EngineInfo.Reacao;
    }

    // Trecho de barra dividida só no cálculo apontado por uma mensagem do motor: vira a barra do documento, que a tela mostra.
    private static ResultMessage WholeMembers(ResultMessage m, IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>> pieces)
    {
        if (!m.Entities.Any(e => e.Kind == EntityKind.Member && !pieces.ContainsKey(e.Number)))
            return m;
        var owner = pieces.SelectMany(kv => kv.Value.Select(p => (p.Member, Whole: kv.Key))).ToDictionary(x => x.Member, x => x.Whole);
        return m with { Entities = [.. m.Entities.Select(e => e.Kind == EntityKind.Member && owner.TryGetValue(e.Number, out var w) ? new EntityRef(EntityKind.Member, w) : e).Distinct()] };
    }

    /// <summary>Motor que gerou os números (nome e versão), para a tela dizer de onde vêm (ADR 0017, item 5).</summary>
    public EngineInfo Engine { get; }

    /// <summary>Direção do desaprumo h/333 com que se calculou (imperfeição geométrica inicial); nula sem ela.</summary>
    public SwayImperfection? Sway { get; init; }

    /// <summary>
    /// Combinações resolvidas com P-Delta (2ª ordem); falso na análise linear do Reação; nulo quando os números vêm de
    /// outro motor ou de fora, que não dizem a ordem.
    /// </summary>
    public bool? SecondOrder { get; init; }

    /// <summary>
    /// Modelo com EI e EA das barras de aço a 80 % (imperfeições iniciais de material, NBR 8800:2024, 4.10.7.1.2), que deu as
    /// combinações últimas da 2ª ordem; nulo quando a estrutura é de pequena deslocabilidade ou a conta é de 1ª ordem.
    /// </summary>
    public StructuralModel? Reduced { get; init; }

    /// <summary>Fator crítico ao giro em planta (<see cref="TwistStability"/>); nulo em 2ª ordem ou sem pavimento rígido.</summary>
    public double? TwistFactor { get; init; }

    /// <summary>Modelo no prumo, com os comprimentos do documento; é o próprio <see cref="Model"/> sem imperfeição.</summary>
    public StructuralModel? Plumb { get => field ?? Model; init; }

    public static ResultSet Empty { get; } = new(-1, null, [], []);

    public long Version { get; }

    /// <summary>Modelo do núcleo usado no cálculo (os números dos elementos são os do documento).</summary>
    public StructuralModel? Model { get; }

    public IReadOnlyList<ResultState> States { get; }

    public IReadOnlyList<ResultMessage> Messages { get; }

    public bool HasErrors => Messages.Any(m => m.Severity == MessageSeverity.Error);

    public bool HasResults => States.Count > 0;

    /// <summary>
    /// Junta os estados e as mensagens de outro cálculo do mesmo modelo (modal ou flambagem depois da estática), tirando
    /// os estados do mesmo tipo que o outro traz (calcular a modal de novo troca os modos).
    /// </summary>
    public ResultSet Append(ResultSet other)
    {
        if (other.Version != Version || Model is null)
            return other;
        var kinds = other.States.Select(s => s.Kind).ToHashSet();
        return new ResultSet(Version, Model, States.Where(s => !kinds.Contains(s.Kind)).Concat(other.States).ToList(),
            Messages.Concat(other.Messages).ToList(), Engine) { Sway = Sway, Plumb = Plumb, SecondOrder = kinds.Contains(ResultKind.Combination) ? other.SecondOrder : SecondOrder,
            TwistFactor = kinds.Contains(ResultKind.Combination) ? other.TwistFactor : TwistFactor,
            Reduced = kinds.Contains(ResultKind.Combination) ? other.Reduced : Reduced };
    }
}

/// <summary>
/// Forma de um modo (vibração ou flambagem) como estado de resultados: só deslocamentos, sem esforços nem reações. Dentro
/// da barra, a deformada é cúbica (Hermite) pelas translações e rotações dos nós.
/// </summary>
/// <remarks>shortcut: a barra com extremidade articulada usa a rotação do nó, não a da ponta solta; troque pela forma
/// do motor quando ele der a deformada do modo dentro da barra.</remarks>
public sealed class ModeShapeState(IReadOnlyDictionary<int, NodeDisplacement> shape, StructuralModel model) : IResultState
{
    private readonly Dictionary<int, Member> _members = model.Members.ToDictionary(m => m.Id);

    public NodeDisplacement Displacement(int nodeId) =>
        shape.TryGetValue(nodeId, out var d) ? d : new NodeDisplacement(nodeId, 0, 0, 0, 0, 0, 0);

    public SupportReaction Reaction(int nodeId) => new(nodeId, 0, 0, 0, 0, 0, 0);

    public InternalForces InternalForcesAt(int memberId, double x) => new(x, 0, 0, 0, 0, 0, 0);

    public ShellForces Shell(int shellId) => new(shellId, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Deslocamento global no ponto a x metros do início da barra (Hermite nas translações e rotações dos nós).</summary>
    public (double Ux, double Uy, double Uz) At(int memberId, double x)
    {
        var m = _members[memberId];
        var (a, b) = (Displacement(m.Start.Id), Displacement(m.End.Id));
        double L = m.Length, t = Math.Clamp(x / L, 0, 1);
        double ex = (m.End.X - m.Start.X) / L, ey = (m.End.Y - m.Start.Y) / L, ez = (m.End.Z - m.Start.Z) / L;
        // Inclinação da deformada nas pontas: θ × e (rotação pequena aplicada ao eixo da barra).
        (double X, double Y, double Z) Slope(NodeDisplacement d) => (d.Ry * ez - d.Rz * ey, d.Rz * ex - d.Rx * ez, d.Rx * ey - d.Ry * ex);
        var (sa, sb) = (Slope(a), Slope(b));
        double h1 = 2 * t * t * t - 3 * t * t + 1, h2 = t * t * t - 2 * t * t + t, h3 = -2 * t * t * t + 3 * t * t, h4 = t * t * t - t * t;
        return (h1 * a.Ux + h2 * L * sa.X + h3 * b.Ux + h4 * L * sb.X,
            h1 * a.Uy + h2 * L * sa.Y + h3 * b.Uy + h4 * L * sb.Y,
            h1 * a.Uz + h2 * L * sa.Z + h3 * b.Uz + h4 * L * sb.Z);
    }
}

/// <summary>
/// Verificação e cálculo linear do documento: confere o modelo (ModelValidator), resolve cada caso
/// (LinearStaticAnalysis), as combinações por superposição (CombinationAnalysis) e monta a envoltória das combinações
/// (ResultEnvelope). Os erros do motor viram mensagens com os elementos envolvidos, em vez de exceções.
/// </summary>
public static class AnalysisRunner
{
    // O modelo de análise não sabe de onde vieram os trechos; o Prepare anota aqui e o ResultSet lê ao montar os estados.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel, IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>>> Pieces = new();

    /// <summary>Trechos das barras divididas só no cálculo, para o modelo que o <see cref="Prepare"/> devolveu (nulo se nenhum).</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<PieceSpan>>? PiecesOf(StructuralModel model) =>
        Pieces.TryGetValue(model, out var p) ? p : null;

    // O modelo de antes da divisão, com as barras inteiras do documento: as ligações olham a barra pela ponta, e a viga
    // dividida pela malha da laje só tinha o primeiro trecho com o número dela (a outra ponta "não chegava ao nó").
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel, StructuralModel> Whole = new();

    /// <summary>Modelo com as barras inteiras, para o modelo dividido que o <see cref="Prepare"/> devolveu (nulo se nada foi dividido).</summary>
    public static StructuralModel? WholeOf(StructuralModel model) => Whole.TryGetValue(model, out var w) ? w : null;

    // I_ef/I_a que o Prepare pôs em cada viga mista: a verificação da flecha precisa saber, senão divide pela inércia mista duas vezes.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel, IReadOnlyDictionary<int, double>> Composite = new();

    /// <summary>Fator da rigidez mista de cada barra do modelo preparado; nulo quando não há viga mista.</summary>
    public static IReadOnlyDictionary<int, double>? CompositeOf(StructuralModel prepared) => Composite.TryGetValue(prepared, out var c) ? c : null;

    // As nervuras e faixas de cada laje (AnalysisModel.PlateRibs) do modelo calculado: as verificações das lajes refaziam o
    // modelo de análise inteiro só para achá-las (~9 s no prédio de aço com laje mista).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel, IReadOnlyDictionary<int, IReadOnlyList<int>>> Ribs = new();

    /// <summary>Nervuras de cada laje no modelo calculado pelo <see cref="Prepare"/>; nulo se o modelo não veio dele.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<int>>? RibsOf(StructuralModel model) =>
        Ribs.TryGetValue(model, out var r) ? r : null;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<StructuralModel, IReadOnlyDictionary<int, IReadOnlyList<int>>> Solids = new();

    /// <summary>Cascas das regiões maciças de cada laje (AnalysisModel.PlateSolidShells) no modelo calculado pelo <see cref="Prepare"/>; nulo se o modelo não veio dele.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<int>>? SolidShellsOf(StructuralModel model) =>
        Solids.TryGetValue(model, out var r) ? r : null;

    /// <summary>
    /// Combinações resolvidas uma a uma (tirantes, base que descola, P-Delta) guardam cada uma os seus deslocamentos e
    /// esforços: ~110 B por nó, ~300 B por barra e ~820 B por casca do modelo calculado, mais ~50 kB fixos (medido no
    /// galpão com ponte rolante em P-Delta, 0,38 MB por combinação, e no prédio de aço com laje mista, já com as cargas
    /// dos casos compartilhadas e os esforços das barras em vetor único). Se não
    /// couberem em 80% da memória livre, devolve a mensagem que impede o cálculo; senão, nulo. Melhor avisar antes do
    /// que o computador travar no meio do cálculo.
    /// </summary>
    internal static ResultMessage? CombinationMemory(StructuralModel model, int combinations, long freeBytes)
    {
        var each = 110L * model.Nodes.Count + 300L * model.Members.Count + 820L * model.Shells.Count + 50_000;
        var need = each * combinations;
        if (need <= SmallNeed || need <= 0.8 * freeBytes)
            return null;
        return new ResultMessage(MessageSeverity.Error, MemoryShortCode,
            $"As {combinations} combinações, resolvidas uma a uma (tirantes, base que descola ou 2ª ordem), precisam de cerca de " +
            $"{need / 1e9:0.0} GB para guardar os resultados, e há {freeBytes / 1e9:0.0} GB livres. Nada foi calculado. Feche outros " +
            "programas, reduza as combinações (menos posições da ponte rolante, casos reunidos em grupos de cargas) ou, na 2ª ordem, use a rigidez geométrica única na configuração da análise.", []);
    }

    /// <summary>Antes de recusar, libera o que o cálculo anterior já soltou (o número da última coleta ainda o conta) e confere de novo.</summary>
    internal static ResultMessage? CombinationMemory(StructuralModel model, int combinations, Func<bool, long> freeMemory) =>
        CombinationMemory(model, combinations, freeMemory(false)) is null ? null : CombinationMemory(model, combinations, freeMemory(true));

    // Pedido pequeno nunca é recusado: com o computador cheio, um galpão de 50 MB cabe do mesmo jeito que o resto do programa.
    private const long SmallNeed = 500_000_000;

    /// <summary>Código do erro de <see cref="CombinationMemory(StructuralModel, int, long)"/>: combinações que não cabem na memória livre, nada calculado.</summary>
    public const string MemoryShortCode = "MEMORIA_INSUFICIENTE";

    /// <summary>Memória física livre (bytes) na última coleta, ou agora se <paramref name="collect"/>.</summary>
    internal static long FreeMemory(bool collect)
    {
        // Devolve ao sistema o que já foi solto: a coleta comum guarda essa memória para o próprio programa, e ela contava como ocupada
        // (soltos 9,8 GB, o número ainda dizia 0,6 GB livres e um galpão que cabia era recusado).
        if (collect)
            GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        // Os números são os do começo da última coleta: sem nenhuma ainda, viriam zerados, e os da que acabou de soltar são os de antes dela.
        var info = GC.GetGCMemoryInfo();
        if (collect || info.Index == 0)
        {
            GC.Collect(0);
            info = GC.GetGCMemoryInfo();
        }

        return info.TotalAvailableMemoryBytes <= 0 ? long.MaxValue : Math.Max(0, info.TotalAvailableMemoryBytes - info.MemoryLoadBytes);
    }

    /// <summary>Só a verificação do modelo, sem calcular.</summary>
    public static IReadOnlyList<ResultMessage> Verify(ModelDocument document)
    {
        using var profileScope = Catalog.ProfileScope.For(document);
        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(document);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return [new ResultMessage(MessageSeverity.Error, "DOCUMENTO", e.Message, [])];
        }

        // Modelo e cargas de cada caso: as duas etapas da lista oficial que rodam sem calcular (ModelValidator.Checks).
        var issues = ModelValidator.Validate(model); // já confere os casos de carga
        return issues.Select(ToMessage).Concat(PanelsWithoutWind(model)).Concat(ExposedWithoutWindMessages(model)).Concat(UncoveredFaceMessages(model)).Concat(DefaultClassMessages(model)).Concat(WeakVariableMessages(model)).Concat(SlabsWithoutLiveLoadMessages(model)).Concat(StaleWind(model)).Concat(StaleArrangements(model)).Concat(PanelsOffPlane(model)).Concat(LooseSlabEdge.Check(model)).Concat(HiddenCollectors.Check(model)).Concat(PlateOverlap.Check(model)).ToList();
    }

    /// <summary>
    /// Barras dentro do contorno de um pano, mas fora do plano dele por poucos centímetros: a carga delas vai toda para as
    /// que estão no plano (a terça da cumeeira, no galpão refeito pelo assistente, recebia o vento do telhado inteiro).
    /// </summary>
    private static IEnumerable<ResultMessage> PanelsOffPlane(StructuralModel model)
    {
        foreach (var panel in model.LoadPanels)
        {
            var heavy = model.LoadCases.Any(c => c.PanelLoads.Any(l => l.Panel == panel.Id)) && panel.Validate().Count == 0
                ? PanelLoadDistribution.Concentrated(model, panel) : [];
            if (heavy.Count > 0)
                yield return new ResultMessage(MessageSeverity.Warning, "PANO_CARGA_CONCENTRADA",
                    $"Pano {panel.Id}: {heavy.Count} barra(s) recebem bem mais que a faixa delas: {string.Join("; ", heavy.Take(4).Select(h => string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"barra {h.Member.Id} com {h.Width:0.##} m de largura de carga para {h.Strip:0.##} m de faixa")))}{(heavy.Count > 4 ? "…" : "")}. Confira se as barras vizinhas estão no plano do pano e se a direção do vão está certa.",
                    [.. heavy.Select(h => EntityRef.Member(h.Member.Id))]);
            var off = PanelLoadDistribution.OffPlane(model, panel);
            if (off.Count > 0)
                yield return new ResultMessage(MessageSeverity.Warning, "PANO_FORA_DO_PLANO",
                    $"Pano {panel.Id}: {off.Count} barra(s) dentro do contorno ficaram fora do plano dele (até {off.Max(o => o.Offset) * 1000:0} mm) e não recebem a carga, que vai para as que estão no plano. Confira a altura dos cantos do pano: barras {string.Join(", ", off.Take(8).Select(o => o.Member.Id))}{(off.Count > 8 ? "…" : "")}.",
                    [.. off.Select(o => EntityRef.Member(o.Member.Id))]);
        }
    }

    /// <summary>
    /// Panos escolhidos para o vento que nenhum caso de vento gerado carrega (vazio sem casos de vento). Pendência contra a
    /// segurança que não some depois da geração: o "O que falta", o resultado e o memorial leem daqui (PANO_SEM_VENTO).
    /// </summary>
    public static IReadOnlyList<int> UnloadedWindPanels(StructuralModel model)
    {
        var cases = model.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        if (cases.Count == 0)
            return [];
        var loaded = cases.SelectMany(c => c.PanelLoads).Where(l => l.Value != 0).Select(l => l.Panel).ToHashSet();
        var chosen = model.Wind?.Panels?.ToHashSet();
        var picked = model.LoadPanels.Where(p => chosen?.Contains(p.Id) != false).ToList();
        var interior = Reacao.Codes.Wind.WindCaseGenerator.InteriorPanels(picked).Select(p => p.Id).ToHashSet();   // pisos internos: sem vento de propósito
        return picked.Where(p => !loaded.Contains(p.Id) && !interior.Contains(p.Id)).Select(p => p.Id).ToList();
    }

    /// <summary>
    /// Nomes dos casos de vento gerados que não batem com o que o gerador dá hoje, pela geometria, pelos dados do vento ou
    /// por correção do próprio gerador depois que o vento foi gerado (arquivo antigo). Se a quantidade de casos mudou ou o
    /// gerador recusa o modelo, todos. Vazio sem dados de vento ou sem casos gerados.
    /// </summary>
    public static IReadOnlyList<string> StaleWindCases(StructuralModel model)
    {
        var stored = model.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        if (model.Wind is null || stored.Count == 0)
            return [];
        IReadOnlyList<LoadCase> generated;
        try
        {
            generated = Reacao.Codes.Wind.WindCaseGenerator.Generate(model).Cases.Select(c => c.Case).ToList();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return [.. stored.Select(c => c.Name)];
        }

        if (generated.Count != stored.Count)
            return [.. stored.Select(c => c.Name)];
        static string Text(LoadCase c) => string.Join(";", c.PanelLoads
            .OrderBy(l => l.Panel).ThenBy(l => l.Direction).Select(l => $"{l.Panel}:{l.Direction}:{Math.Round(l.Value, 3)}"));
        // Pela origem e pelas pressões: o caso "canto" da planta em L tem a mesma origem do caso normal e saía sempre velho.
        return [.. stored.Where(s => !generated.Any(g => g.WindOrigin == s.WindOrigin && Text(g) == Text(s))).Select(s => s.Name)];
    }

    // Vento velho no resultado e no memorial: sem isto, o aviso só aparecia ao abrir o arquivo e no "O que falta".
    private static IEnumerable<ResultMessage> StaleWind(StructuralModel model)
    {
        var stale = StaleWindCases(model);
        return stale.Count == 0 ? [] : [new ResultMessage(MessageSeverity.Warning, "VENTO_DESATUALIZADO",
            $"Vento desatualizado: os casos {string.Join(", ", stale.Take(6))}{(stale.Count > 6 ? "…" : "")} diferem do que o gerador dá hoje (geometria ou dados do vento mudados, ou cálculo do gerador corrigido depois que o vento foi gerado). Gere o vento de novo em Cargas > Vento antes de confiar nos resultados.", [])];
    }

    // Os arranjos são cópias parciais da sobrecarga: mudada ela ou o piso, ficam velhos (o Calcular da tela os refaz antes).
    private static IEnumerable<ResultMessage> StaleArrangements(StructuralModel model) =>
        model.LoadGroups.Any(g => g.IsArrangement) && Editing.CombinationEdits.ArrangementsAreStale(ModelBridge.FromModel(model))
            ? [new ResultMessage(MessageSeverity.Warning, "SOBRECARGA_ALTERNADA_DESATUALIZADA",
                "Os casos da sobrecarga alternada entre vãos diferem das cargas, da geometria ou do critério de agora. Gere as combinações de novo antes de confiar nos resultados.", [])]
            : [];

    /// <summary>
    /// Panos escolhidos para o vento que nenhum caso gerado carrega (telhado fora das tabelas da norma, por exemplo): o
    /// aviso do gerador só aparece na hora de gerar, e sem ele a sucção que falta passa despercebida no resultado.
    /// </summary>
    /// <summary>
    /// Lajes sem nenhuma carga em caso variável (LAJE_SEM_SOBRECARGA): a NBR 6120:2019 pede carga de uso em todo piso
    /// (6.1, Tabela 10) e, na cobertura, a de manutenção (6.4). Conta a pressão e a carga em linha da laje e o pano de carga
    /// cujo centro fica no plano e dentro da caixa da laje. Sem caso variável no modelo, não avisa (modelo de estudo).
    /// </summary>
    public static IReadOnlyList<int> SlabsWithoutLiveLoad(StructuralModel model)
    {
        var live = model.LoadCases.Where(c => c.Nature == LoadNature.Variable).ToList();
        if (live.Count == 0) return [];
        var loaded = live.SelectMany(c => c.PlatePressures.Select(l => l.Plate).Concat(c.PlateLineLoads.Select(l => l.Plate))).ToHashSet();
        var panels = live.SelectMany(c => c.PanelLoads.Select(l => l.Panel)).Distinct()
            .Select(model.FindLoadPanel).OfType<LoadPanel>().Select(p => p.Outline.Aggregate(Vector3.Zero, (a, b) => a + b) * (1.0 / p.Outline.Count)).ToList();
        return model.Plates.Where(p => p.Kind == PlateKind.Slab && Math.Abs(PlaneGeometry.Normal(p.Outline).Z) > 0.5 && !loaded.Contains(p.Id)
                && !panels.Any(c => OnPlate(p, c)))
            .Select(p => p.Id).ToList();

        // shortcut: caixa da laje em vez do contorno; laje em L com pano no recorte passa por carregada.
        static bool OnPlate(Plate plate, Vector3 c)
        {
            var n = PlaneGeometry.Normal(plate.Outline);
            if (Math.Abs(Vector3.Dot(c - plate.Outline[0], n)) > 0.01) return false;
            return c.X >= plate.Outline.Min(q => q.X) - 0.01 && c.X <= plate.Outline.Max(q => q.X) + 0.01
                && c.Y >= plate.Outline.Min(q => q.Y) - 0.01 && c.Y <= plate.Outline.Max(q => q.Y) + 0.01;
        }
    }

    private static IEnumerable<ResultMessage> SlabsWithoutLiveLoadMessages(StructuralModel model)
    {
        var bare = SlabsWithoutLiveLoad(model);
        return bare.Count == 0 ? [] : [new ResultMessage(MessageSeverity.Warning, "LAJE_SEM_SOBRECARGA",
            $"Laje(s) sem carga em nenhum caso variável: {string.Join(", ", bare.Take(12).Select(id => $"L{id}"))}{(bare.Count > 12 ? "…" : "")}. Contra a segurança: a NBR 6120 pede a carga de uso do piso (Tabela 10) e, na cobertura, a de manutenção (6.4). Ponha a carga num caso de natureza variável, ou confira se ela veio por outro caminho (cargas nos nós).", [])];
    }

    /// <summary>
    /// Barras acima do topo dos panos de vento (VOLUME_SEM_VENTO): caixa d'água, casa de máquinas ou andar recuado lançados
    /// sem pano nas faces ficam sem força de vento nenhuma. Devolve a cota mais alta das barras e o topo dos panos, ou nulo
    /// quando não há casos de vento gerados ou nada passa de 0,5 m acima dos panos.
    /// </summary>
    // shortcut: olha só a altura; volume ao lado, fora do contorno dos panos e mais baixo, não é achado.
    public static (double Top, double PanelTop, IReadOnlyList<int> Members)? ExposedWithoutWind(StructuralModel model)
    {
        if (!model.LoadCases.Any(c => c.WindOrigin is not null)) return null;
        var chosen = model.Wind?.Panels?.ToHashSet();
        var panels = model.LoadPanels.Where(p => chosen?.Contains(p.Id) != false).ToList();
        if (panels.Count == 0) return null;
        var panelTop = panels.Max(p => p.Outline.Max(v => v.Z));
        var above = model.Members.Where(m => Math.Max(m.Start.Z, m.End.Z) > panelTop + 0.5).ToList();
        return above.Count == 0 ? null : (above.Max(m => Math.Max(m.Start.Z, m.End.Z)), panelTop, above.Select(m => m.Id).ToList());
    }

    private static IEnumerable<ResultMessage> ExposedWithoutWindMessages(StructuralModel model) =>
        ExposedWithoutWind(model) is { } x
            ? [new ResultMessage(MessageSeverity.Warning, "VOLUME_SEM_VENTO",
                string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"Há barras até {x.Top:0.##} m, acima do topo dos panos de vento ({x.PanelTop:0.##} m): o volume de cima (caixa d'água, casa de máquinas, andar recuado) não recebe vento. Contra a segurança: lance panos nas faces expostas desse volume, inclua-os nos panos do vento e gere o vento de novo."),
                [.. x.Members.Take(50).Select(EntityRef.Member)])]
            : [];

    /// <summary>
    /// Fachadas sem pano de vento, ou com panos que não chegam à cobertura, nos panos escolhidos para o vento gerado
    /// (FACE_SEM_VENTO): a força da direção sai só com as outras faces. Vazio sem casos de vento gerados.
    /// </summary>
    public static IReadOnlyList<(string Side, double? Top, double Needed)> UncoveredWindFaces(StructuralModel model)
    {
        if (!model.LoadCases.Any(c => c.WindOrigin is not null)) return [];
        var chosen = model.Wind?.Panels?.ToHashSet();
        return Reacao.Codes.Wind.WindCaseGenerator.UncoveredFaces(model.LoadPanels.Where(p => chosen?.Contains(p.Id) != false));
    }

    private static IEnumerable<ResultMessage> UncoveredFaceMessages(StructuralModel model)
    {
        var faces = UncoveredWindFaces(model);
        if (faces.Count == 0) return [];
        var pt = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        var what = string.Join("; ", faces.Select(f => f.Top is { } t ? string.Create(pt, $"{f.Side} com panos só até {t:0.##} m (cobertura em {f.Needed:0.##} m)") : $"{f.Side} sem pano"));
        return [new ResultMessage(MessageSeverity.Warning, "FACE_SEM_VENTO",
            $"Fachada(s) sem vento: {what}. O vento que bate nelas não tem onde agir, e a força dessas direções sai só com as outras faces. Contra a segurança: lance os panos dessas fachadas, inclua-os nos panos do vento e gere o vento de novo; fachada aberta entra como pano com abertura dominante.", [])];
    }

    /// <summary>
    /// Casos sem classe própria de γ (permanente) ou de ψ (uso), que nas combinações da NBR 8681 levam a classe de maior
    /// coeficiente (CLASSE_PADRAO). Pela verificação da própria norma (PADRAO_GAMMA, PADRAO_PSI); vazio se todos têm classe.
    /// </summary>
    public static IReadOnlyList<string> CasesWithDefaultClass(StructuralModel model)
    {
        var rules = Reacao.Codes.Nbr.Nbr8681.Edition2025;
        return rules.Check(model, model.Criteria ?? rules.NewCriteria())
            .Where(i => i.Id is "PADRAO_GAMMA" or "PADRAO_PSI")
            .Select(i => model.LoadCases.FirstOrDefault(c => i.Message.StartsWith($"Caso \"{c.Name}\":", StringComparison.Ordinal))?.Name)
            .OfType<string>().Distinct().ToList();
    }

    private static IEnumerable<ResultMessage> DefaultClassMessages(StructuralModel model)
    {
        var names = CasesWithDefaultClass(model);
        return names.Count == 0 ? [] : [new ResultMessage(MessageSeverity.Warning, "CLASSE_PADRAO",
            $"Caso(s) sem classe própria: {string.Join(", ", names)}. Nas combinações o permanente leva γg 1,5 (elementos construtivos em geral, o maior da NBR 8681) e o variável leva ψ0/ψ1/ψ2 de 0,8/0,7/0,6 (bibliotecas, depósitos, garagens). Contra a segurança quando o caso tem água de caixa d'água ou silo (reservatório: 1,0/1,0/1,0, nota da Tabela 6) ou ponte rolante (viga de rolamento: ψ0 1,0); nos outros, a favor, mas sem casar com a obra. Escolha a classe em Tabelas > Casos (colunas Classe γ e Classe ψ), ou a classe de ψ das cargas de uso em Critérios, e gere as combinações de novo.", [])];
    }

    /// <summary>Menor γq das combinações últimas normais da NBR 8681 (Tabela 4: 1,2 em temperatura e cargas de uso leves).</summary>
    private const double SmallestGammaQ = 1.2;

    /// <summary>
    /// Com combinações últimas escritas à mão, os casos não permanentes que nunca entram como ação principal (fator ≥ γq em
    /// nenhuma delas, ou fora de todas): o projeto com só "1,4G + 0,98Q + 1,4V" fica sem a "1,4G + 1,4Q" e a carga de uso
    /// das vigas e lajes sai 30% menor. Última = gerada pela norma ou, à mão, com nome que não começa com "ELS", a mesma
    /// regra de <see cref="ResultDesignForces"/>.
    /// </summary>
    public static IReadOnlyList<(string Case, double Largest)> VariablesNeverPrincipal(StructuralModel model)
    {
        static bool Ultimate(LoadCombination c) => c.Kind == CombinationKind.User
            ? !c.Name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase)
            : c.Kind is CombinationKind.UltimateNormal or CombinationKind.UltimateSpecial or CombinationKind.UltimateExceptional;
        var ultimate = model.Combinations.Where(Ultimate).ToList();
        if (!ultimate.Any(c => c.Kind == CombinationKind.User))
            return [];
        return model.LoadCases
            .Where(c => c.Nature is LoadNature.Unspecified or LoadNature.Variable or LoadNature.Wind or LoadNature.Temperature
                && c.Occurrence == LoadOccurrence.Normal && (c.IncludeSelfWeight || c.HasAppliedLoads))
            .Select(c => (Case: c.Name, Largest: ultimate.SelectMany(u => u.Terms).Where(t => ReferenceEquals(t.Case, c)).Select(t => t.Factor).DefaultIfEmpty(0).Max()))
            .Where(x => x.Largest < SmallestGammaQ - 1e-6).ToList();
    }

    private static IEnumerable<ResultMessage> WeakVariableMessages(StructuralModel model)
    {
        var weak = VariablesNeverPrincipal(model);
        return weak.Count == 0 ? [] : [new ResultMessage(MessageSeverity.Warning, "VARIAVEL_NUNCA_PRINCIPAL",
            string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"Caso(s) que não entram como ação principal em nenhuma combinação última: {string.Join("; ", weak.Select(w => w.Largest == 0 ? $"{w.Case} (fora de todas)" : $"{w.Case} (no máximo {w.Largest:0.###})"))}. Cada ação variável precisa de uma combinação em que ela é a principal, com γq inteiro (1,4 ou 1,5; nunca abaixo de 1,2), e as outras com γq·ψ0 (NBR 8681, 5.1.3.1 e Tabela 4): sem isso o esforço dela sai menor do que a norma pede, contra a segurança. Gere as combinações da NBR 8681 em Carregamentos > Combinações ou escreva a que falta (por exemplo 1,4G + 1,4Q). Se o caso é permanente, marque a natureza dele em Tabelas > Casos."), [])];
    }

    private static IEnumerable<ResultMessage> PanelsWithoutWind(StructuralModel model)
    {
        var bare = UnloadedWindPanels(model);
        return bare.Count == 0 ? [] : [new ResultMessage(MessageSeverity.Warning, "PANO_SEM_VENTO",
            $"Pano(s) sem vento em todos os casos gerados: {string.Join(", ", bare.Select(id => $"P{id}"))}. Contra a segurança: a NBR 6123 não dá coeficiente para eles nesta geometria (o motivo aparece em Cargas > Vento ao gerar de novo). Saídas: informe a pressão à mão nos casos de vento desses panos, ou rode o túnel virtual (OpenFOAM) e use os casos dele.", [])];
    }

    /// <summary>
    /// Passo comum aos motores: monta o modelo do núcleo e confere. Devolve o modelo (nulo se o documento não converte)
    /// e as mensagens; com erro nas mensagens ou sem casos, não há o que calcular.
    /// </summary>
    /// <summary>
    /// Leva a rigidez das ligações gravadas ao cálculo como mola (8.3); falso calcula com as liberações que o usuário
    /// lançou nas pontas. Vale para todos os motores e análises.
    /// </summary>
    public static bool UseConnectionStiffness { get; set; } = true;

    /// <summary>
    /// Carga concentrada no steel deck com capa repartida pelas faixas na largura efetiva (EN 1994-1-1 9.4.3, pelo Anexo N
    /// da NBR 8800). Desligada, a carga fica no nó da capa.
    /// </summary>
    public static bool SpreadDeckPointLoads { get; set; } = true;

    /// <summary>Código da mensagem "nenhuma combinação última porque a norma não as gerou" (limite de combinações).</summary>
    public const string CombinationsMissingCode = "COMBINACOES_NAO_GERADAS";

    /// <summary>
    /// Sem combinação última no modelo, o motivo quando a geração da NBR 8681 passa do limite (galpão com ponte rolante):
    /// o cálculo dos casos sai, mas nada é verificado, e a tela e o memorial precisam dizer por quê. Nulo nos outros casos
    /// (outros erros dos critérios já aparecem na tabela de combinações).
    /// </summary>
    internal static string? CombinationsNotGenerated(StructuralModel model)
    {
        if (model.Combinations.Any(c => c.Kind is CombinationKind.UltimateNormal or CombinationKind.UltimateSpecial or CombinationKind.UltimateExceptional or CombinationKind.User)
            || !model.LoadCases.Any(c => c.Nature != LoadNature.Unspecified))
            return null;
        var rules = Reacao.Codes.Nbr.Nbr8681.Edition2025;
        var limit = rules.Generate(model, model.Criteria ?? rules.NewCriteria()).Issues.FirstOrDefault(i => i.Kind == Reacao.Codes.CriteriaIssueKind.Error && i.Id == "LIMITE");
        return limit is null ? null
            : $"Nada foi verificado (barras, ligações e fundações): o modelo não tem combinação última e as combinações da NBR 8681 não foram geradas. {limit.Message}";
    }

    /// <summary>
    /// Perfis de catálogo com a deformação por cortante (viga de Timoshenko, decisão do João em 26/12): a seção que aponta
    /// para um perfil simples e não tem área de cisalhamento ganha a do catálogo (<see cref="Reacao.Catalogs.Sections.ShearAreas"/>,
    /// pela energia do fluxo de cisalhamento), e o produto de inércia da cantoneira e do Z, que não vai ao arquivo. Perfil
    /// composto, seção variável e seção sem catálogo ficam como estão; o L de concreto só ganha o produto de inércia.
    /// </summary>
    private static StructuralModel WithShearAreas(StructuralModel model)
    {
        var known = new Dictionary<Section, Section>(ReferenceEqualityComparer.Instance);
        foreach (var m in model.Members.ToList())
        {
            if (!m.IsPrismatic || m.Section is not { } s || s is not { ShearAreaY: 0, ShearAreaZ: 0 } && s.ProductOfInertia != 0)
                continue;
            if (!known.TryGetValue(s, out var full))
                known[s] = full = Sheared(s);
            if (!ReferenceEquals(full, s) && !full.Equals(s))
                model.ReplaceMember(m.With(section: full));
        }

        return model;

        // Arquivo antigo, CSV, IFC: a seção sem referência é ligada ao catálogo pelo nome e pelas propriedades (CatalogLink).
        static Section Sheared(Section s)
        {
            // O CSV renomeia "W 310 x 38,7 (2)" a seção que repete o nome de outra; a área e a inércia ainda conferem no link.
            var bare = s with { Name = System.Text.RegularExpressions.Regex.Replace(s.Name ?? "", @" \(\d+\)$", "") };
            // O L de concreto é paramétrico, sem ligação com o catálogo: o produto de inércia sai da designação.
            if (ConcreteSections.TryParse(bare.Name, out var concrete) && concrete is { Shape: ProfileShape.ConcreteL })
                return Math.Abs(s.Area - concrete.Properties.Area) > 0.02 * s.Area ? s
                    : s with { ProductOfInertia = concrete.ToCoreSection(s.AxisOnLocalY == SectionAxis.Y ? BendingAxis.Y : BendingAxis.X).ProductOfInertia };
            if ((s.Profile is null ? CatalogLink.Linked(bare)?.Profile : s.Profile) is not { Arrangement: null } r
                || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == r.Catalog) is not { } catalog || !catalog.TryFind(r.Designation, out var profile))
                return s;
            var axis = s.AxisOnLocalY ?? (s.InertiaY >= s.InertiaZ ? SectionAxis.X : SectionAxis.Y);
            var full = profile.ToCoreSection(axis == SectionAxis.Y ? BendingAxis.Y : BendingAxis.X, shearDeformation: true);
            // O produto de inércia (cantoneira, Z) não vai ao arquivo: volta do catálogo.
            return s is { ShearAreaY: 0, ShearAreaZ: 0 }
                ? s with { ShearAreaY = full.ShearAreaY, ShearAreaZ = full.ShearAreaZ, ProductOfInertia = full.ProductOfInertia }
                : s with { ProductOfInertia = full.ProductOfInertia };
        }
    }

    /// <summary>Soma o peso do enchimento das lajes treliçadas e de vigota (<see cref="Reacao.Codes.Concrete.Slabs.SlabTypeDesign.FillerWeight"/>)
    /// aos casos com peso próprio do modelo que vai para o cálculo; devolve as lajes e o peso, kN/m².</summary>
    internal static IReadOnlyList<(Plate Plate, double Weight)> AddFiller(StructuralModel model)
    {
        var cases = model.LoadCases.Where(c => c.IncludeSelfWeight).ToList();
        var filled = cases.Count == 0 ? [] : model.Plates.Where(p => p is { Kind: PlateKind.Slab, System: not null })
            .Select(p => (Plate: p, Weight: Reacao.Codes.Concrete.Slabs.SlabTypeDesign.FillerWeight(p.System!) ?? 0)).Where(x => x.Weight > 0).ToList();
        foreach (var c in cases)
            foreach (var (plate, weight) in filled)
                c.Add(new PlatePressure(plate.Id, -weight * c.SelfWeightFactor, ShellLoadDirection.GlobalZ));
        return filled;
    }

    public static (StructuralModel? Model, List<ResultMessage> Messages, bool CanRun) Prepare(ModelDocument document)
    {
        using var profileScope = Catalog.ProfileScope.For(document);
        // Casos de imperfeição global (desaprumo como força nocional): as forças gravadas ficam velhas quando a troca muda os
        // perfis ou o usuário muda uma carga. Entram vazios e são refeitos no fim, com o modelo de análise já preparado.
        var notional = document.LoadCases.Any(c => c.Imperfection is not null);
        if (notional)
            document = document with { LoadCases = document.LoadCases.Select(c => c.Imperfection is null ? c : c with { Loads = [] }).ToImmutableList() };
        StructuralModel model;
        try
        {
            model = ModelBridge.ToModel(document);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return (null, [new ResultMessage(MessageSeverity.Error, "DOCUMENTO", e.Message, [])], false);
        }

        model = WithShearAreas(model);
        var messages = ModelValidator.Validate(model).Select(ToMessage).Concat(PanelsWithoutWind(model)).Concat(ExposedWithoutWindMessages(model)).Concat(UncoveredFaceMessages(model)).Concat(DefaultClassMessages(model)).Concat(WeakVariableMessages(model)).Concat(SlabsWithoutLiveLoadMessages(model)).Concat(StaleWind(model)).Concat(StaleArrangements(model)).Concat(PanelsOffPlane(model)).Concat(LooseSlabEdge.Check(model)).Concat(HiddenCollectors.Check(model)).ToList();
        if (messages.Any(m => m.Severity == MessageSeverity.Error))
            return (model, messages, false);
        if (model.LoadCases.Count == 0)
        {
            messages.Add(new ResultMessage(MessageSeverity.Error, "SEM_CASOS", "", []));
            return (model, messages, false);
        }

        if (CombinationsNotGenerated(model) is { } why)
            messages.Add(new ResultMessage(MessageSeverity.Error, CombinationsMissingCode, why, []));

        // Ligações gravadas (8.3): a rigidez S_i de cada uma entra como mola na ponta da barra apoiada, antes do modelo de
        // análise, que leva a mola ao trecho da ponta quando divide a barra.
        if (UseConnectionStiffness && model.Connections.Count > 0)
        {
            var source = model;
            var springs = Reacao.Connections.Analysis.ConnectionSprings.Apply(source,
                c => Reacao.Connections.Design.ConnectionStiffness.Initial(source, c).Initial);
            model = springs.Model;
            messages.AddRange(springs.Notes.Select(n => new ResultMessage(MessageSeverity.Note, "LIGACAO_RIGIDEZ", n, [])));
        }

        // Viga mista (critério composite.*): a rigidez à flexão no eixo forte é a da seção mista, I_ef, e não a do perfil;
        // sem isso a laje do modelo, mais rígida, leva a carga das secundárias para as vigas dos pilares.
        var composite = model.Members.Select(m => (Member: m, Factor: Reacao.Codes.Design.SteelMemberDesigner.CompositeBendingFactor(model, m)))
            .Where(x => x.Factor is not null).ToList();
        if (composite.Count > 0)
        {
            var copy = Reacao.Core.IO.ModelFile.FromJson(Reacao.Core.IO.ModelFile.ToJson(model), out _);
            copy.Connections = model.Connections;
            foreach (var p in model.LoadPanels)
                copy.SetLoadPanel(p);
            foreach (var (m, factor) in composite)
            {
                var own = copy.Members.First(x => x.Id == m.Id);
                var k = own.Modifiers ?? new StiffnessModifiers();
                copy.ReplaceMember(own.WithModifiers(k with { BendingY = k.BendingY * factor!.Value }));
            }

            model = copy;
            messages.Add(new ResultMessage(MessageSeverity.Note, "VIGA_MISTA_RIGIDEZ",
                $"Vigas mistas com a inércia efetiva da seção mista na análise (NBR 8800:2024, L.5.2.2.1): {string.Join(", ", composite.Select(x => x.Member.Id).Order())}.", []));
        }

        // Viga na direção fina de pilar alongado, com a opção desligada: o engaste sai maior que o real, e o momento no vão, menor.
        if (!model.Analysis.FlexibleWideColumns && Reacao.Core.Preprocessing.BeamColumnJoints.Ends(model).Where(e => e.WidthRatio < 0.6)
                .Select(e => e.MemberId).Distinct().Order().ToList() is { Count: > 0 } wide)
            messages.Add(new ResultMessage(MessageSeverity.Note, "PILAR_ALONGADO",
                $"Vigas {string.Join(", ", wide)}: chegam na direção fina de um pilar alongado e contam com a largura toda dele, o que diminui o momento no vão. A opção \"Faixa efetiva no pilar alongado\" (Configuração > Análise) usa só a faixa que trabalha com a viga.",
                wide.Select(id => new EntityRef(EntityKind.Member, id)).ToList()));

        // Formato 7: panos de carga, disposição considerada no cálculo e placas-objeto viram entrada do solver no
        // modelo de análise do núcleo (ADR 0050); o modelo do usuário não muda (ADR 0031).
        if (Reacao.Core.Preprocessing.AnalysisModel.IsNeeded(model))
        {
            Reacao.Core.Preprocessing.AnalysisModel analysis;
            if (AddFiller(model) is { Count: > 0 } filled)
                messages.Add(new ResultMessage(MessageSeverity.Note, "ENCHIMENTO_PESO",
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"Peso do enchimento somado ao peso próprio: {string.Join("; ", filled.Select(x => $"laje {x.Plate.Name ?? x.Plate.Id.ToString()}, {x.Weight:0.00} kN/m²"))}."),
                    [.. filled.Select(x => new EntityRef(EntityKind.Plate, x.Plate.Id))]));
            try
            {
                analysis = Reacao.Core.Preprocessing.AnalysisModel.Build(model, deckLoadWidth: SpreadDeckPointLoads
                    ? (topping, position, span, width) => Reacao.Codes.Nbr.Nbr8800CompositeSlab.LoadWidth(0, topping, 0, position, span, width)
                    : null);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                messages.Add(new ResultMessage(MessageSeverity.Error, "MODELO_DE_ANALISE", e.Message, []));
                return (model, messages, false);
            }

            Ribs.AddOrUpdate(analysis.Model, analysis.PlateRibs);
            Solids.AddOrUpdate(analysis.Model, analysis.PlateSolidShells);
            var locked = model.Plates.Where(p => SlabChecks.TwistLocked(analysis.Model, p)).ToList();
            if (locked.Count > 0)
                messages.Add(new ResultMessage(MessageSeverity.Warning, "NERVURADA_EM_TRIANGULOS",
                    $"Lajes {string.Join(", ", locked.Select(p => p.Name ?? p.Id.ToString()))}: {SlabChecks.TwistLockedText}",
                    locked.Select(p => new EntityRef(EntityKind.Plate, p.Id)).ToList()));
            messages.AddRange(analysis.Notes.Select(n => new ResultMessage(MessageSeverity.Note, "MODELO_DE_ANALISE", n, [])));
            messages.AddRange(analysis.LostLoads.Select(n => new ResultMessage(MessageSeverity.Warning, "CARGA_FORA_DO_CALCULO", n, [])));
            if (analysis.MemberPieces.Count > 0)
            {
                // Os resultados das barras divididas são lidos pelos trechos (ResultState.Locate): a tela continua
                // mostrando a barra inteira do documento.
                // As nervuras da laje (geradas no modelo de análise) não estão no documento: o comprimento sai dos trechos.
                var lengths = model.Members.ToDictionary(m => m.Id, m => m.Length);
                var pieces = analysis.Model.Members.ToDictionary(m => m.Id, m => m.Length);
                double Length(int id, IReadOnlyList<Reacao.Core.Preprocessing.MemberPiece> parts) =>
                    lengths.TryGetValue(id, out var l) ? l : parts.Sum(p => pieces[p.MemberId]) / parts.Sum(p => p.End - p.Start);
                Whole.AddOrUpdate(analysis.Model, model);
                Pieces.AddOrUpdate(analysis.Model, analysis.MemberPieces.ToDictionary(kv => kv.Key, kv =>
                {
                    var length = Length(kv.Key, kv.Value);
                    return (IReadOnlyList<PieceSpan>)kv.Value.Select(p => new PieceSpan(p.MemberId, p.Start * length, p.End * length)).ToList();
                }));
            }

            return (Notional(analysis.Model), messages, true);
        }

        return (Notional(model), messages, true);

        // Cargas da origem já repartidas (panos nas barras, barras divididas) e peso próprio com os perfis da hora.
        StructuralModel Notional(StructuralModel m)
        {
            if (composite.Count > 0)
                Composite.AddOrUpdate(m, composite.ToDictionary(x => x.Member.Id, x => x.Factor!.Value));
            if (notional)
                foreach (var c in m.LoadCases.Where(c => c.Imperfection is not null))
                    messages.AddRange(Reacao.Codes.Imperfections.NotionalLoads.Fill(m, c).Select(n => new ResultMessage(MessageSeverity.Note, "IMPERFEICAO", n, [])));
            return m;
        }
    }

    /// <summary>Barra de um só sentido ou base que descola: a combinação só vale resolvida como caso único.</summary>
    internal static bool OneWay(StructuralModel model) => model.Members.Any(m => m.AxialLimit != AxialLimit.None || m.Foundation is { Contact: not FoundationContact.Both })
        || model.Shells.Any(s => s.FoundationModulus > 0 && s.FoundationContact != FoundationContact.Both);

    /// <param name="secondOrder">
    /// Combinações com P-Delta: cada combinação é resolvida como caso único pelo <c>PDeltaAnalysis</c>, com a tolerância do
    /// projeto. Os casos isolados continuam lineares. Nulo: o que o projeto pede em <c>Analysis.PDelta.Enabled</c>.
    /// </param>
    public static ResultSet Run(ModelDocument document, long version, CancellationToken cancel = default, IProgress<AnalysisProgress>? progress = null,
        bool? secondOrder = null)
    {
        var pDelta = secondOrder ?? document.Analysis.PDelta.Enabled;
        using var profileScope = Catalog.ProfileScope.For(document);
        // Com uma barra por lado, a rigidez geométrica cúbica perde parte do P-δ dentro da barra perto da carga crítica
        // (pilar em balanço a 0,8·P_cr: 2,3% a menos no topo; com 2 trechos, menos de 1%). Só na 2ª ordem, as barras de
        // pórtico vão em 2 trechos; o documento não muda.
        var divided = pDelta && document.Analysis.MemberDivisions < SecondOrderDivisions;
        if (divided)
            document = document with { Analysis = document.Analysis with { MemberDivisions = SecondOrderDivisions } };
        var (prepared, messages, canRun) = Prepare(document);
        if (divided)
            messages.Add(new ResultMessage(MessageSeverity.Note, "SEGUNDA_ORDEM_DIVISOES",
                $"2ª ordem: cada barra de pórtico foi dividida em {SecondOrderDivisions} trechos só nesta análise, para pegar o efeito P-δ dentro da barra.", []));
        if (MissingPhysicalNonlinearity(document) is { } nlf)
            messages.Add(nlf);
        if (CantileverColumns(document) is { } cantilevers)
            messages.Add(cantilevers);
        if (!canRun)
            return new ResultSet(version, prepared, [], messages);
        var model = prepared!;
        // Imperfeição geométrica inicial do projeto (formato 16): desaprumo aplicado aos nós antes de casos e combinações.
        var sway = model.Analysis.Imperfection;
        if (sway is not null)
        {
            model = Reacao.Core.Preprocessing.GeometricImperfection.Sway(prepared!, sway.X, sway.Y, sway.Ratio);
            if (PiecesOf(prepared!) is { } pieces)
                Pieces.AddOrUpdate(model, pieces);
            if (WholeOf(prepared!) is { } whole)
                Whole.AddOrUpdate(model, whole);
            if (RibsOf(prepared!) is { } ribs)
                Ribs.AddOrUpdate(model, ribs);
        }

        var states = new List<ResultState>();
        var nonlinear = new HashSet<LoadCase>(ReferenceEqualityComparer.Instance);
        // Com barra de um só sentido (ou base que descola) o que vale é a combinação, resolvida como caso único: um caso
        // sozinho pode deixar as diagonais todas frouxas e virar mecanismo (o peso sem a protensão dos tirantes, por exemplo).
        var oneWay = OneWay(model);
        // Rigidez geométrica única: as combinações saem da soma dos casos e não guardam um resultado inteiro cada.
        var summable = pDelta && model.Analysis.PDelta.SingleGeometricStiffness && !oneWay && model.Solids.Count == 0 && !model.Analysis.ConstructionSequence;
        if ((oneWay || pDelta) && !summable && model.Combinations.Count > 0 &&
            CombinationMemory(model, model.Combinations.Count, FreeMemory) is { } tooBig)
        {
            messages.Add(tooBig);
            return new ResultSet(version, model, [], messages) { Sway = sway, Plumb = prepared };
        }

        var total = model.LoadCases.Count + model.Combinations.Count;
        var done = 0;
        var gate = new object();
        // Casos e combinações do mesmo modelo repetem a matriz (toda ela, ou por conjunto de barras desligadas): o
        // primeiro caso fatora e os outros aproveitam.
        var factors = new LinearStaticAnalysis.FactorCache();
        // Casos e combinações são independentes entre si: resolvidos em paralelo e juntados na ordem do modelo. Cada
        // um guarda a própria fatoração enquanto roda: com a memória apertada, o próximo espera um terminar (lotes).
        var batch = new MemoryGate(new MemoryWatch(() => factors.LatestBytes is > 0 and var bytes
            ? MemoryWatch.PerSolve(bytes) * Environment.ProcessorCount : long.MaxValue).Tight);
        void ForEach(int from, int to, Func<int, string> name, Action<int> solve) =>
            Parallel.For(from, to, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                batch.Enter();
                try
                {
                    lock (gate)
                        progress?.Report(new AnalysisProgress(done, total, name(i)));
                    solve(i);
                    lock (gate)
                        done++;
                }
                finally
                {
                    batch.Exit();
                }
            });

        // Cada resultado traz de novo os avisos da conferência do modelo: aparecem uma vez só, sem o nome do estado (num
        // galpão com ponte rolante eram milhares de mensagens iguais). Os que a conferência do documento já deu não voltam.
        var ofModel = factors.Validate(model).Where(i => i.Severity == IssueSeverity.Warning).Select(i => i.Diagnostic).DistinctBy(d => (d.Code, d.Message)).ToList();
        messages.AddRange(ofModel.Where(d => !messages.Any(m => m.Code == d.Code && m.Text == d.Message))
            .Select(d => new ResultMessage(MessageSeverity.Note, d.Code, d.Message, d.Entities)).ToList());
        var repeated = ofModel.Select(d => (d.Code, d.Message)).ToHashSet();
        IEnumerable<ResultMessage> StateMessages(MessageSeverity severity, IEnumerable<Diagnostic> notes, string state) =>
            notes.Where(d => !repeated.Contains((d.Code, d.Message))).Select(d => FromDiagnostic(severity, d, state));
        var cases = new (AnalysisResult? Result, Exception? Error)[model.LoadCases.Count];
        // Efeito construtivo: casos permanentes pavimento a pavimento, pelos níveis do prédio (os mesmos da estabilidade).
        var levels = model.Analysis.ConstructionSequence ? StoreyBuilder.Levels(model).Levels : [];
        var sequenced = new CombinedResult?[model.LoadCases.Count];
        var unsequenced = new string?[model.LoadCases.Count];
        void SolveCase(int i)
        {
            try
            {
                if (levels.Count >= 2 && model.LoadCases[i].Nature == LoadNature.Permanent)
                {
                    try
                    {
                        sequenced[i] = ConstructionSequence.Run(model, model.LoadCases[i], levels);
                        // O P-Delta soma a diferença entre as etapas e a carga de uma vez: precisa também da segunda.
                        if (pDelta && !oneWay)
                            cases[i] = (LinearStaticAnalysis.Run(model, model.LoadCases[i], factors), null);
                        return;
                    }
                    catch (NotSupportedException e)
                    {
                        unsequenced[i] = e.Message;
                    }
                }

                cases[i] = (LinearStaticAnalysis.Run(model, model.LoadCases[i], factors), null);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                cases[i] = (null, e);
            }
        }

        ForEach(0, 1, i => model.LoadCases[i].Name, SolveCase);
        ForEach(1, cases.Length, i => model.LoadCases[i].Name, SolveCase);

        // Efeito construtivo ligado sem efeito: só os casos permanentes entram por etapas, e só com dois pavimentos ou mais.
        if (model.Analysis.ConstructionSequence && (levels.Count < 2 || !model.LoadCases.Any(c => c.Nature == LoadNature.Permanent)))
            messages.Add(new ResultMessage(MessageSeverity.Warning, "EFEITO_CONSTRUTIVO_SEM_EFEITO", levels.Count < 2
                ? "O efeito construtivo está ligado, mas o modelo não tem dois pavimentos: todos os casos foram calculados com a carga de uma vez."
                : "O efeito construtivo está ligado, mas nenhum caso é de natureza permanente, e só esses entram pavimento a pavimento: todos foram calculados com a carga de uma vez. Marque o peso próprio e as cargas permanentes como permanentes e calcule de novo.", []));

        var solved = new Dictionary<LoadCase, AnalysisResult>(ReferenceEqualityComparer.Instance);
        var staged = new Dictionary<LoadCase, CombinedResult>(ReferenceEqualityComparer.Instance);
        var atOnce = new Dictionary<LoadCase, AnalysisResult>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < cases.Length; i++)
        {
            var lc = model.LoadCases[i];
            if (unsequenced[i] is { } why)
                messages.Add(new ResultMessage(MessageSeverity.Note, "EFEITO_CONSTRUTIVO_IGNORADO",
                    $"O caso \"{lc.Name}\" foi calculado com a carga de uma vez: {why}", []));
            if (sequenced[i] is { } sequence)
            {
                staged[lc] = sequence;
                if (cases[i].Result is { } whole)
                    atOnce[lc] = whole;
                states.Add(new ResultState(lc.Name, ResultKind.Case, sequence));
                messages.Add(new ResultMessage(MessageSeverity.Note, "EFEITO_CONSTRUTIVO",
                    $"O caso \"{lc.Name}\" foi aplicado pavimento a pavimento ({levels.Count} etapas, efeito construtivo).", []));
                messages.AddRange(StateMessages(MessageSeverity.Note, sequence.Diagnostics, lc.Name));
            }
            else if (cases[i].Result is { } r)
            {
                solved[lc] = r;
                states.Add(new ResultState(lc.Name, ResultKind.Case, r));
                if (r.Diagnostics.Any(d => d.Code == "ANALISE_NAO_LINEAR"))
                    nonlinear.Add(lc);
                messages.AddRange(StateMessages(MessageSeverity.Note, r.Diagnostics, lc.Name));
            }
            else
            {
                var m = FromException(cases[i].Error!, lc.Name);
                messages.Add(oneWay && model.Combinations.Count > 0
                    ? m with { Severity = MessageSeverity.Note, Code = "CASO_ISOLADO_SEM_SOLUCAO", Text = m.Text + " " + OneWayCaseNote }
                    : m);
            }
        }

        // Combinações só quando todos os casos foram resolvidos (a superposição precisa de todos); com barra de um só
        // sentido cada combinação é resolvida sozinha.
        var combined = new List<(string Name, IResultState State)>();
        var fixedGeometric = summable && staged.Count == 0 && model.Combinations.Count > 0 && solved.Count == model.LoadCases.Count;
        if (pDelta && model.Analysis.PDelta.SingleGeometricStiffness && !fixedGeometric && model.Combinations.Count > 0)
            messages.Add(new ResultMessage(MessageSeverity.Note, "PDELTA_RIGIDEZ_UNICA_IGNORADA",
                "P-Delta por combinação: a rigidez geométrica única não vale com barras só de tração ou compressão, base que descola, sólidos, efeito construtivo ou caso sem solução.", []));
        if (fixedGeometric)
        {
            try
            {
                foreach (var (name, state, notes) in SingleGeometric(model, solved, factors, messages))
                {
                    combined.Add((name, state));
                    states.Add(new ResultState(name, ResultKind.Combination, state));
                    messages.AddRange(StateMessages(MessageSeverity.Warning, notes, name));
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                messages.Add(FromException(e, "P-Delta"));
            }
        }
        else if (states.Count == model.LoadCases.Count || oneWay)
        {
            var results = new (IResultState? State, IReadOnlyList<Diagnostic> Notes, MessageSeverity Severity, Exception? Error)[model.Combinations.Count];
            if (pDelta && !oneWay)
            {
                factors.ExpectCombinations(model, [.. model.Combinations
                    .Where(c => !c.Terms.Any(t => nonlinear.Contains(t.Case)) && c.Terms.All(t => solved.ContainsKey(t.Case)))
                    .Select(c => (IReadOnlyList<(AnalysisResult, double)>)[.. c.Terms.Select(t => (solved[t.Case], t.Factor))])]);
            }

            ForEach(0, results.Length, i => model.Combinations[i].Name, i =>
            {
                var c = model.Combinations[i];
                try
                {
                    // Barra só de tração (ou base que descola) não se soma: a combinação vira um caso único com as ações
                    // majoradas, como no CYPE 3D com tirantes (lote C de 05/12, ADR 0037).
                    var single = oneWay || c.Terms.Any(t => nonlinear.Contains(t.Case));
                    if (pDelta || single)
                    {
                        var r = pDelta
                            ? PDeltaAnalysis.Run(model, LoadCase.FromCombination(c), cancel, null, model.Analysis.PDelta.Tolerance, model.Analysis.PDelta.MaxIterations, factors,
                                c.Terms.All(t => solved.ContainsKey(t.Case)) ? c.Terms.Select(t => (solved[t.Case], t.Factor)).ToList() : null)
                            : CombinationAnalysis.RunAsSingleCase(model, c, factors);
                        // Sem a cópia majorada das cargas das barras em cada combinação, mil combinações cabem em ~0,3 GB
                        // em vez de ~3 GB (galpão com ponte rolante e tirantes).
                        CombinationAnalysis.ShareCaseLoads(r, c);
                        // Com o efeito construtivo, o P-Delta do prédio pronto recebe a diferença de 1ª ordem das etapas.
                        var sequencedTerms = c.Terms.Any(t => staged.ContainsKey(t.Case));
                        if (pDelta && !single && sequencedTerms)
                        {
                            var added = CombinationAnalysis.AddConstructionSequence(r, c, atOnce, staged);
                            results[i] = (added, added.Diagnostics.Where(d => d.Code != "ANALISE_NAO_LINEAR").ToList(), MessageSeverity.Note, null);
                            return;
                        }

                        // shortcut: com barra de um só sentido a combinação carrega o prédio pronto de uma vez: as barras que
                        // trabalham mudam a cada etapa, e a diferença não se soma.
                        var once = sequencedTerms
                            ? [Diagnostic.Create("EFEITO_CONSTRUTIVO_SO_LINEAR", $"A combinação \"{c.Name}\" foi resolvida como caso único e não tem o efeito construtivo.")]
                            : Array.Empty<Diagnostic>();
                        results[i] = (r, r.Diagnostics.Where(d => d.Code != "ANALISE_NAO_LINEAR").Concat(once).ToList(), MessageSeverity.Note, null);
                        return;
                    }

                    var sum = CombinationAnalysis.Run(model, [c], solved, staged)[0];
                    results[i] = (sum, sum.Diagnostics, MessageSeverity.Warning, null);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    results[i] = (null, [], MessageSeverity.Error, e);
                }
            });

            foreach (var (c, r) in model.Combinations.Zip(results))
            {
                if (r.State is null)
                {
                    messages.Add(FromException(r.Error!, c.Name));
                    continue;
                }

                combined.Add((c.Name, r.State));
                states.Add(new ResultState(c.Name, ResultKind.Combination, r.State));
                messages.AddRange(StateMessages(r.Severity, r.Notes, c.Name));
            }
        }

        var reduced = pDelta && combined.Count > 0 ? ReduceStiffness() : null;
        var twist = pDelta ? null : TwistFactor(model, combined, factors);
        if (twist < TwistLimit)
            messages.Add(TwistWarning(twist.Value));
        messages.AddRange(PulledSlabs(model, combined));
        messages.AddRange(SlabsAtOnce(model));
        factors.Clear();
        if (!pDelta && SwayWarning(model, combined, cancel) is { } warning)
            messages.Add(warning);
        if (combined.Count > 1)
            states.Add(new ResultState("", ResultKind.Envelope, null, new ResultEnvelope(combined)));
        progress?.Report(new AnalysisProgress(total, total, ""));
        return new ResultSet(version, model, states, messages) { Sway = sway, Plumb = prepared, SecondOrder = pDelta, TwistFactor = twist, Reduced = reduced };

        // Média ou grande deslocabilidade: as combinações últimas são refeitas com a rigidez do aço a 80 %; as de serviço e os
        // casos seguem com a integral. Na pequena, nada muda.
        StructuralModel? ReduceStiffness()
        {
            var ultimate = model.Combinations.Where(IsUltimate).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
            if (!combined.Any(c => ultimate.Contains(c.Name)) || StoreyBuilder.Levels(model).Levels.Count == 0 || MaterialImperfection.Reduce(model) is not { } soft)
                return null;
            if (MaterialImperfection.WorstSway(new ResultSet(version, model, states, []) { Sway = sway, Plumb = prepared, SecondOrder = true }, ultimate) is not { Class: not SwayClass.Small } worst)
                return null;
            var softFactors = new LinearStaticAnalysis.FactorCache();
            var again = new (IResultState? State, Exception? Error)[model.Combinations.Count];
            var single = new Dictionary<string, IResultState>(StringComparer.Ordinal);
            if (fixedGeometric)
            {
                try
                {
                    var softCases = new Dictionary<LoadCase, AnalysisResult>(ReferenceEqualityComparer.Instance);
                    foreach (var lc in soft.LoadCases)
                        softCases[lc] = LinearStaticAnalysis.Run(soft, lc, softFactors);
                    foreach (var (name, state, _) in SingleGeometric(soft, softCases, softFactors, []))
                        single[name] = state;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    for (var i = 0; i < again.Length; i++)
                        again[i] = (null, e);
                }
            }

            var redo = Enumerable.Range(0, again.Length).Where(i => ultimate.Contains(model.Combinations[i].Name)).ToList();
            total += redo.Count;
            ForEach(0, redo.Count, k => model.Combinations[redo[k]].Name, k =>
            {
                var i = redo[k];
                var (c, softCombination) = (model.Combinations[i], soft.Combinations[i]);
                if (again[i].Error is not null)
                    return;
                if (single.TryGetValue(c.Name, out var summed))
                {
                    again[i] = (summed, null);
                    return;
                }

                try
                {
                    var r = PDeltaAnalysis.Run(soft, LoadCase.FromCombination(softCombination), cancel, null, model.Analysis.PDelta.Tolerance, model.Analysis.PDelta.MaxIterations, softFactors);
                    CombinationAnalysis.ShareCaseLoads(r, softCombination);
                    again[i] = (!oneWay && !c.Terms.Any(t => nonlinear.Contains(t.Case)) && c.Terms.Any(t => staged.ContainsKey(t.Case))
                        ? CombinationAnalysis.AddConstructionSequence(r, c, atOnce, staged) : r, null);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    again[i] = (null, e);
                }
            });
            softFactors.Clear();

            foreach (var i in redo)
            {
                var name = model.Combinations[i].Name;
                var (inCombined, inStates) = (combined.FindIndex(x => x.Name == name), states.FindIndex(x => x.Kind == ResultKind.Combination && x.Name == name));
                if (inCombined < 0)
                    continue;
                if (again[i].State is { } state)
                {
                    combined[inCombined] = (name, state);
                    states[inStates] = new ResultState(name, ResultKind.Combination, state);
                    continue;
                }

                // Sem equilíbrio com a rigidez reduzida, a combinação não vale com a integral.
                combined.RemoveAt(inCombined);
                states.RemoveAt(inStates);
                messages.Add(FromException(again[i].Error!, name));
            }

            messages.Add(new ResultMessage(MessageSeverity.Note, "RIGIDEZ_REDUZIDA_80",
                $"Estrutura de {(worst.Class == SwayClass.Large ? "grande" : "média")} deslocabilidade (u₂/u₁ ou B2 de {(double.IsInfinity(worst.Ratio) ? "valor não finito" : worst.Ratio.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")))} na combinação \"{worst.Combination}\"): "
                + "as combinações últimas foram calculadas com EI e EA das barras de aço a 80 % (imperfeições iniciais de material, NBR 8800:2024, 4.10.7.1.2). Casos isolados e combinações de serviço seguem com a rigidez integral."
                + (worst.Class == SwayClass.Large ? " Na grande deslocabilidade este procedimento só vale a critério do responsável técnico e com o desaprumo também nas combinações com vento (4.10.7.2): confira as combinações ou enrijeça a estrutura." : string.Empty), []));
            return soft;
        }
    }

    /// <summary>
    /// P-Delta com uma rigidez geométrica só (<see cref="PDeltaSettings.SingleGeometricStiffness"/>): a referência é a
    /// combinação de maior carga vertical; os casos são resolvidos com a rigidez dela e somados em cada combinação. Avisa
    /// onde a compressão de 1ª ordem de uma combinação passa da compressão da referência (ali o P-Delta sai menor).
    /// </summary>
    private static List<(string Name, IResultState State, IReadOnlyList<Diagnostic> Notes)> SingleGeometric(
        StructuralModel model, Dictionary<LoadCase, AnalysisResult> solved, LinearStaticAnalysis.FactorCache factors, List<ResultMessage> messages)
    {
        var vertical = new Dictionary<LoadCase, double>(ReferenceEqualityComparer.Instance);
        foreach (var (lc, r) in solved)
            vertical[lc] = model.Supports.Sum(s => r.Reaction(s.Node.Id).Fz);
        var reference = model.Combinations.MaxBy(c => c.Terms.Sum(t => t.Factor * vertical[t.Case]))!;
        var pdelta = PDeltaAnalysis.FixedGeometric(model, LoadCase.FromCombination(reference), model.LoadCases, model.Analysis.PDelta.Tolerance,
            model.Analysis.PDelta.MaxIterations, factors, out var axial);
        var cases = new Dictionary<LoadCase, AnalysisResult>(ReferenceEqualityComparer.Instance);
        foreach (var (lc, r) in model.LoadCases.Zip(pdelta))
            cases[lc] = r;

        // Compressão de 1ª ordem de cada combinação contra a da referência em 2ª ordem, nas barras com pelo menos 10% da maior
        // compressão (as que fazem P-Delta; uma viga quase sem normal dava razões enormes sem efeito nenhum).
        var largest = axial.Values.Select(Math.Abs).DefaultIfEmpty(0).Max();
        var compressed = model.Members.Where(m => axial[m.Id] < -0.1 * largest).ToList();
        (double Ratio, int Member, string Combination) worst = (1, 0, "");
        foreach (var c in model.Combinations)
            foreach (var m in compressed)
            {
                var n = c.Terms.Sum(t => t.Factor * solved[t.Case].InternalForcesAt(m.Id, m.Length / 2).N);
                if (n / axial[m.Id] > worst.Ratio)
                    worst = (n / axial[m.Id], m.Id, c.Name);
            }

        messages.Add(new ResultMessage(MessageSeverity.Note, "PDELTA_RIGIDEZ_UNICA",
            $"P-Delta com uma rigidez geométrica só, a da combinação \"{reference.Name}\" (maior carga vertical), usada em todas as combinações (como o caso de P-Delta do SAP2000/ETABS).", []));
        if (worst.Ratio > 1 + 1e-6)
            messages.Add(new ResultMessage(MessageSeverity.Warning, "PDELTA_RIGIDEZ_UNICA_COMPRESSAO",
                $"Na combinação \"{worst.Combination}\", a barra {worst.Member} fica {100 * (worst.Ratio - 1):0.#}% mais comprimida que na de referência: ali o P-Delta com rigidez única sai menor que o da própria combinação (contra a segurança). O efeito no momento costuma ser bem menor que essa diferença de compressão: contra o P-Delta completo da OpenSees, a pior diferença foi de 1,2%, com 89% a mais de compressão. Na dúvida, use o P-Delta por combinação.",
                [EntityRef.Member(worst.Member)]));

        return CombinationAnalysis.Run(model, model.Combinations, cases).Zip(model.Combinations)
            .Select(p => (p.Second.Name, (IResultState)p.First, (IReadOnlyList<Diagnostic>)p.First.Diagnostics)).ToList();
    }

    /// <summary>α abaixo do qual a 2ª ordem aumenta o giro em mais de 10 %, o mesmo limite do γz (NBR 6118:2023, 15.5.3).</summary>
    internal const double TwistLimit = 11;

    // Na combinação última de maior carga vertical, que é a que governa.
    private static double? TwistFactor(StructuralModel model, List<(string Name, IResultState State)> combined, LinearStaticAnalysis.FactorCache factors)
    {
        var ultimate = model.Combinations.Where(IsUltimate).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var states = combined.Where(c => ultimate.Contains(c.Name)).Select(c => c.State).ToList();
        if (states.Count == 0)
            return null;
        try
        {
            return TwistStability.CriticalFactor(model, states.MaxBy(s => model.Supports.Sum(p => s.Reaction(p.Node.Id).Fz))!, factors);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null; // é só um aviso: não derruba o cálculo
        }
    }

    private static ResultMessage TwistWarning(double factor) => new(MessageSeverity.Warning, "GIRO_EM_PLANTA_2A_ORDEM",
        (factor <= 1 ? "O prédio é instável ao giro em planta: a carga vertical passa da crítica." : string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
            $"O prédio é pouco rígido ao giro em planta: a 2ª ordem aumenta o giro em {1 / (1 - 1 / factor):0.00} vez(es), acima de 1,10."))
        + " O γz e o B2 só olham as direções X e Y e não mostram isso. Calcule com P-Delta ou afaste do centro os pilares-parede, os núcleos e os contraventamentos"
        + " (critério do programa, com o limite do γz da NBR 6118:2023, 15.5.3).", []);

    /// <summary>Laje contínua com a sobrecarga em todos os vãos ao mesmo tempo, acima do limite da dispensa (NBR 6118:2023, 14.6.6.3).</summary>
    private static IEnumerable<ResultMessage> SlabsAtOnce(StructuralModel model) =>
        Reacao.Codes.Concrete.LiveLoadArrangements.SlabsAtOnce(model).GroupBy(x => x.Inside).Select(g => new ResultMessage(MessageSeverity.Warning, "LAJE_SEM_ALTERNANCIA",
            $"{(g.Count() == 1 ? "Laje contínua" : $"{g.Count()} lajes contínuas")} com sobrecarga acima de 5 kN/m² ou de metade da carga total, aplicada em todos os vãos ao mesmo tempo: o momento positivo do vão pode estar abaixo do real (NBR 6118:2023, 14.6.6.3). "
            + (g.Key ? "Os vãos são de uma placa só, e os casos alternados não a dividem: lance uma placa por vão e gere as combinações de novo." : "Gere as combinações de novo: os casos da sobrecarga alternada saem com elas."),
            [.. g.Select(x => new EntityRef(EntityKind.Plate, x.Plate.Id))]));

    /// <summary>
    /// Lajes de concreto armado puxadas no próprio plano além de fctd na combinação última: transferência entre paredes de
    /// contraventamento, laje que trabalha como viga deitada. A verificação das lajes só olha momentos e cortantes fora do
    /// plano, e a tração passava sem aviso. Hoje ela entra nas barras das maciças e das nervuradas em duas direções. As de baixo de fctd ficam caladas: o concreto não fissura só por ela.
    /// </summary>
    internal static IEnumerable<ResultMessage> PulledSlabs(StructuralModel model, IReadOnlyList<(string Name, IResultState State)> combined)
    {
        var ultimate = model.Combinations.Where(IsUltimate).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var states = combined.Where(c => ultimate.Contains(c.Name)).ToList();
        var shells = model.Shells.ToLookup(s => (s.Id - 1) / AnalysisModel.PlateShellBlock);
        var br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        foreach (var plate in model.Plates.Where(p => p.Kind == PlateKind.Slab && p.Tendons is not { Count: > 0 }).OrderBy(p => p.Id))
        {
            if (Reacao.Codes.Concrete.ConcreteMemberDesigner.FckOf(plate.Material) is not { } fck)
                continue;
            var concrete = new Reacao.Codes.Concrete.ConcreteDesignParameters(fck);
            var fctd = 0.7 * concrete.Fctm / concrete.GammaC; // 8.2.5
            var worst = shells[plate.Id].AsParallel().SelectMany(sh => states.Select(st =>
                {
                    try
                    {
                        var f = st.State.Shell(sh.Id);
                        var n = (f.Nx + f.Ny) / 2 + Math.Sqrt((f.Nx - f.Ny) * (f.Nx - f.Ny) / 4 + f.Nxy * f.Nxy);
                        return (Force: n, Ratio: n / sh.Thickness / fctd, st.Name);
                    }
                    catch (Exception e) when (e is KeyNotFoundException or NotSupportedException)
                    {
                        return default;
                    }
                })).DefaultIfEmpty().MaxBy(x => x.Ratio);
            if (worst.Ratio > 1)
                yield return new ResultMessage(MessageSeverity.Warning, "LAJE_TRACIONADA_NO_PLANO", string.Create(br,
                    $"Laje {plate.Name ?? plate.Id.ToString(br)}: tração no próprio plano de até {worst.Force:0} kN/m na combinação \"{worst.Name}\", acima do que o concreto resiste sem fissurar. ")
                    + (plate.System is null or { Type: SlabType.Solid } or { Type: SlabType.Ribbed, TwoWay: true }
                        ? string.Create(br, $"As barras pedidas na verificação já levam essa tração ({worst.Force / 43.478:0.0} cm²/m nas duas faces juntas, N/fyd com CA-50): ancore e emende para ela junto das paredes e dos pilares que recebem a força.")
                        : string.Create(br, $"As barras das nervuras já levam a parte que segue a direção delas, mas a malha da capa é só a mínima: some a ela {worst.Force / 43.478:0.0} cm²/m na direção da tração (N/fyd, CA-50), junto das paredes e dos pilares que recebem a força.")),
                    [new EntityRef(EntityKind.Plate, plate.Id)]);
        }
    }

    private static bool IsUltimate(LoadCombination c) => c.Kind == CombinationKind.User
        ? !c.Name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase)
        : c.Kind is CombinationKind.UltimateNormal or CombinationKind.UltimateSpecial or CombinationKind.UltimateExceptional;

    /// <summary>
    /// Aço calculado só em 1ª ordem com deslocabilidade média ou grande (u₂/u₁ acima de 1,10;
    /// NBR 8800:2024, 4.10.4): os efeitos globais de 2ª ordem não podem ser desprezados, e o cálculo avisa em
    /// vez de seguir calado. O B2 de cada combinação última (C.2.3), nas duas direções, só aponta as candidatas: o B2 supõe
    /// o deslocamento causado pela força horizontal e passa muito do real quando a carga vertical desloca o pórtico (ponte
    /// rolante no consolo: B2 sem valor finito com u₂/u₁ = 1,02). As três piores vão à P-Delta, e vale a razão medida.
    /// </summary>
    private static ResultMessage? SwayWarning(StructuralModel model, IReadOnlyList<(string Name, IResultState State)> combined, CancellationToken cancel)
    {
        if (!model.Members.Any(m => m.Material.Kind == MaterialKind.Steel))
            return null;
        var ultimate = model.Combinations.Where(IsUltimate)
            .ToDictionary(c => c.Name, StringComparer.Ordinal);
        if (ultimate.Count == 0 || StoreyBuilder.Levels(model).Levels.Count == 0)
            return null;
        var candidates = combined.Where(c => ultimate.ContainsKey(c.Name)).AsParallel()
            .SelectMany(c => new[] { 0, 1 }.Select(axis => (c.Name, c.State, Axis: axis, Input: StoreyBuilder.Build(model, c.State, axis))))
            .Where(x => x.Input is not null)
            .Select(x =>
            {
                try
                {
                    var r = GlobalStability.Sway(x.Input!.Drifts);
                    return (x.Name, x.State, x.Axis, r.Ratio, Sway: r.Class != SwayClass.Small);
                }
                catch (ArgumentException e) when (e.Message.Contains("instável", StringComparison.Ordinal))
                {
                    return (x.Name, x.State, x.Axis, Ratio: double.PositiveInfinity, Sway: true);
                }
                catch (ArgumentException)
                {
                    return default;
                }
            })
            .Where(x => x.Sway).OrderByDescending(x => x.Ratio).ThenBy(x => x.Name, StringComparer.Ordinal).Take(3).ToList();
        const double small = 1.10, large = 1.40;
        var tops = model.Members.Where(m => m.Design?.Role == MemberRole.Column || Math.Abs(m.Start.X - m.End.X) + Math.Abs(m.Start.Y - m.End.Y) < 1e-6)
            .Select(m => m.Start.Z > m.End.Z ? m.Start.Id : m.End.Id).Distinct().ToList();
        (string Name, int Axis, double Ratio)? worst = null;
        foreach (var c in candidates)
        {
            double ratio;
            try
            {
                var second = PDeltaAnalysis.Run(model, LoadCase.FromCombination(ultimate[c.Name]), cancel, null,
                    model.Analysis.PDelta.Tolerance, model.Analysis.PDelta.MaxIterations);
                double U(IResultState s, int n) => c.Axis == 0 ? s.Displacement(n).Ux : s.Displacement(n).Uy;
                // u₂/u₁ no topo de pilar que mais anda em 1ª ordem, na direção estudada.
                var node = tops.MaxBy(n => Math.Abs(U(c.State, n)));
                var u1 = U(c.State, node);
                ratio = Math.Abs(u1) < 1e-9 ? 1 : U(second, node) / u1;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                ratio = double.PositiveInfinity; // a P-Delta não fecha: instável em 2ª ordem
            }

            if (ratio > small && (worst is null || ratio > worst.Value.Ratio))
                worst = (c.Name, c.Axis, ratio);
        }

        if (worst is not { } w)
            return null;
        var value = double.IsInfinity(w.Ratio) ? "sem valor (a P-Delta não converge: instável)" : w.Ratio.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        return new ResultMessage(MessageSeverity.Warning, "SEGUNDA_ORDEM_NECESSARIA",
            $"Cálculo só em 1ª ordem, mas a estrutura é de {(w.Ratio > large ? "grande" : "média")} deslocabilidade: u₂/u₁ chega a {value} na combinação \"{w.Name}\", direção {(w.Axis == 0 ? "X" : "Y")} " +
            $"(NBR 8800:2024, 4.10.4, limite {small.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}). Os efeitos globais de 2ª ordem não podem ser desprezados: calcule pelo botão P-Delta ou ligue \"Combinações com P-Delta\" na configuração da análise.", []);
    }

    /// <summary>Análise modal com as configurações do projeto (modos, massas, rigidez): um estado por modo.</summary>
    /// <summary>
    /// Pórtico de concreto (pilar de concreto) sem a não linearidade física aproximada da NBR 6118:2023, 15.7.3, em
    /// todas as vigas, pilares e lajes de concreto: o γz, os deslocamentos e os esforços saem com a rigidez integral, contra a
    /// segurança. O modelo não muda: o aviso diz onde ligar.
    /// </summary>
    internal static ResultMessage? MissingPhysicalNonlinearity(ModelDocument document)
    {
        var concrete = document.Members.Values.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete);
        if (!concrete.Any(m => Editing.CriterionEdits.Effective(document, m).Role == MemberRole.Column)
            || Editing.ConcreteSettingsEdits.HasPhysicalNonlinearity(document))
            return null;
        return new ResultMessage(MessageSeverity.Warning, "CONCRETO_SEM_NAO_LINEARIDADE_FISICA",
            "Pórtico de concreto sem a não linearidade física aproximada (NBR 6118:2023, 15.7.3: 0,8 nos pilares, 0,4 nas vigas e 0,3 nas lajes) em todas as peças: "
            + "o γz, os deslocamentos e os esforços saíram com rigidez acima da que a norma aceita, contra a segurança. Ligue-a na aba Concreto e calcule de novo.", []);
    }

    /// <summary>
    /// Prumadas de concreto com todas as vigas de uma direção (X ou Y) rotuladas e fator acima de 0,4 nela: nessa direção o pilar
    /// trabalha em balanço, engastado só na base, e El Debs (Concreto pré-moldado, 2000, 3.7) usa 0,4·EI no lugar do fator de
    /// pórtico. Parede ou barra de contraventamento calam o aviso na direção em que estão.
    /// </summary>
    internal static ResultMessage? CantileverColumns(ModelDocument document)
    {
        // A peça trabalha na direção de que está a 60° ou menos.
        static bool Along(double dx, double dy, int axis) => Math.Abs(axis == 0 ? dx : dy) >= 0.5 * Math.Sqrt(dx * dx + dy * dy) - 1e-9 && dx * dx + dy * dy > 1e-12;
        static (double Dx, double Dy) Course(Member m) => (m.End.X - m.Start.X, m.End.Y - m.Start.Y);
        var roles = document.Members.Values.Select(m => (Member: m, Editing.CriterionEdits.Effective(document, m).Role)).ToList();
        static (double, double) Plan(Node n) => (Math.Round(n.X, 3), Math.Round(n.Y, 3));
        var ends = roles.Where(r => r.Role != MemberRole.Column)
            .SelectMany(r => new[] { (At: Plan(r.Member.Start), r.Member.Start.Z, r.Member.ConnectionAtStart.My, r.Member), (At: Plan(r.Member.End), r.Member.End.Z, r.Member.ConnectionAtEnd.My, r.Member) }).ToLookup(e => e.At);
        var slabs = document.Plates.Values.Where(p => p is { Kind: PlateKind.Slab, Hinged: false }).ToList();
        var soft = new SortedSet<int>();
        for (var axis = 0; axis < 2; axis++)
        {
            bool Braced((double Dx, double Dy) d) => Along(d.Dx, d.Dy, axis);
            if (roles.Any(r => r.Role == MemberRole.Brace && Braced(Course(r.Member)))
                || document.Plates.Values.Any(p => p.Kind == PlateKind.Wall && p.Outline.Zip(p.Outline.Skip(1)).Any(e => Braced((e.Second.X - e.First.X, e.Second.Y - e.First.Y)))))
                continue;
            foreach (var line in roles.Where(r => r.Role == MemberRole.Column && r.Member.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete && Plan(r.Member.Start) == Plan(r.Member.End))
                         .Select(r => r.Member).GroupBy(m => Plan(m.Start)))
            {
                var nodes = line.SelectMany(m => new[] { m.Start, m.End }).DistinctBy(n => n.Id).ToList();
                var (low, high) = (nodes.Min(n => n.Z), nodes.Max(n => n.Z));
                var beams = ends[line.Key].Where(e => e.Z > low + 1e-3 && e.Z <= high + 1e-3 && Course(e.Member) is var d && Along(d.Dx, d.Dy, axis)).ToList();
                if (beams.Count > 0 && beams.All(b => b.My == 0) && !nodes.Any(n => n.Z > low + 1e-3 && slabs.Any(p => SlabChecks.OnPlane(p, n))))
                    soft.UnionWith(line.Where(m => Bending(m, axis) > 0.4 + 1e-9).Select(m => m.Id));
            }
        }

        // Fator à flexão para deslocar em X (0) ou Y (1): o do eixo local perpendicular; girado, o maior dos dois.
        static double Bending(Member m, int axis)
        {
            var (a, y, z) = (m.LocalAxes(), m.Modifiers?.BendingY ?? 1, m.Modifiers?.BendingZ ?? 1);
            return Math.Abs(a[2, axis]) > 0.99 ? y : Math.Abs(a[1, axis]) > 0.99 ? z : Math.Max(y, z);
        }

        return soft.Count == 0 ? null : new ResultMessage(MessageSeverity.Warning, "PILAR_EM_BALANCO_RIGIDEZ",
            $"{(soft.Count == 1 ? "Um pilar de concreto só tem" : $"{soft.Count} pilares de concreto só têm")} vigas rotuladas em X ou em Y e {(soft.Count == 1 ? "trabalha" : "trabalham")} em balanço nessa direção, com a rigidez à flexão acima de 0,4·EcIc. "
            + "O 0,8 da NBR 6118:2023, 15.7.3, vale para pilares de pórtico; no engastado só na base, El Debs (Concreto pré-moldado, 2000, 3.7) usa 0,4, e com 0,8 o γz e os deslocamentos saem menores, contra a segurança. "
            + "Se nada mais trava o prédio, digite 0,4 nos pilares, na configuração do concreto, e calcule de novo.", [.. soft.Select(id => new EntityRef(EntityKind.Member, id))]);
    }

    public static ResultSet RunModal(ModelDocument document, long version, CancellationToken cancel = default)
    {
        var (prepared, messages, canRun) = Prepare(document);
        if (prepared is null || messages.Any(m => m.Severity == MessageSeverity.Error && m.Code != "SEM_CASOS"))
            return new ResultSet(version, prepared, [], messages);
        var model = prepared;
        var s = model.Analysis.Modal;
        // Capa sem flexão entre vigotas: sem prender, os nós soltos vibram sozinhos (modos falsos).
        if (LooseToppingNodes.TieToRibs(model) is > 0 and var tied)
            messages.Add(new ResultMessage(MessageSeverity.Note, "CAPA_SOLTA_MODAL",
                $"{tied} nós da capa entre vigotas ou faixas (sem flexão no modelo) acompanham na vertical a vigota mais próxima na análise modal: a massa deles anda com ela, sem modos locais da capa.", []));
        try
        {
            var options = new ModalOptions
            {
                Mass = s.Mass == ModalMassFormulation.Lumped ? MassFormulation.Lumped : MassFormulation.Consistent,
                MaterialMass = s.MaterialMass,
                RotaryInertia = s.RotaryInertia,
                StiffnessCase = s.StiffnessCase,
                NodalMasses = s.MassFromLoads.Count == 0 ? [] : MassSource.FromLoads(model, s.MassFromLoads.Select(t => (t.Case, t.Factor)), s.Gravity),
            };
            var r = ModalAnalysis.Run(model, s.Modes, cancel, null, options);
            var requested = r.Modes.Count;
            r = MoreModesForSeismic(model, r, options, messages, cancel);
            messages.AddRange(r.Diagnostics.Select(d => FromDiagnostic(MessageSeverity.Note, d, "Modal")));
            if (WalkwayVibration.Check(model, r) is { } walk)
                messages.Add(new ResultMessage(walk.Verdict!.Ok ? MessageSeverity.Ok : MessageSeverity.Warning, "VIBRACAO_PASSARELA",
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                        $"Vibração da passarela (NBR 8800:2024, I.2.4, pelo modo vertical): f₀ = {walk.Symbols![0].Value:0.00} Hz, a_p = {walk.Value:0.000} m/s² para a_lim = {walk.Symbols[4].Value:0.00} m/s² (β = {walk.Symbols[3].Value:0.###}), {walk.Verdict.Utilization * 100:0} %{(walk.Verdict.Ok ? "" : ": não atende")}."), []));
            if (WalkwayVibration.Lateral(model, r) is { } side)
                messages.Add(new ResultMessage(side.Verdict!.Ok ? MessageSeverity.Ok : MessageSeverity.Warning, "VIBRACAO_LATERAL_PASSARELA",
                    string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                        $"Vibração lateral da passarela (Sétra 2006, 4.2, pelo modo lateral): f_h = {side.Value:0.00} Hz, {(side.Verdict.Ok ? "acima da" : "dentro da")} faixa de 0,5 a 1,2 Hz do caminhar{(side.Verdict.Ok ? "" : ": não atende")}.{(side.Comment is null ? "" : " " + side.Comment)}"), []));
            var states = r.Modes.Select(m => new ResultState($"Modo {m.Number}", ResultKind.Mode, new ModeShapeState(m.Shape, model))
            {
                Mode = new ModeInfo(m.Number, m.Frequency, m.Period, m.MassRatio),
            }).ToList();

            // Casos sísmicos gravados (7.2c, formato 16): espectro de resposta sobre os modos acima. Cada grandeza é um
            // máximo provável, sempre positivo.
            foreach (var sc in model.SeismicCases)
            {
                try
                {
                    states.Add(new ResultState(sc.Name, ResultKind.Seismic, ResponseSpectrumAnalysis.Run(r, sc)));
                    messages.Add(new ResultMessage(MessageSeverity.Note, "CASO_SISMICO", $"{sc.Name}: {SeismicNote}", []));
                    // Modos de menos: a resposta espectral sai menor que a real, sem erro nenhum (contra a segurança).
                    foreach (var d in Enumerable.Range(0, 3).Where(d => sc.Factors[d] != 0))
                    {
                        var captured = r.Modes.Sum(m => m.MassRatio[d]);
                        if (captured < SeismicMassRatio)
                            messages.Add(new ResultMessage(MessageSeverity.Warning, "ESPECTRO_MASSA_INSUFICIENTE",
                                $"{sc.Name}: os {r.Modes.Count} modos calculados somam {captured:P0} da massa em {"XYZ"[d]}, abaixo dos 90% que a NBR 15421:2006 (10.1) pede; a resposta espectral sai menor que a real. Aumente o número de modos da análise modal" + (r.Modes.Count > requested ? $" (o programa já subiu de {requested} para {r.Modes.Count} e parou no limite de tempo, memória ou modos)." : ".") , []));
                    }
                }
                catch (ArgumentException e)
                {
                    messages.Add(new ResultMessage(MessageSeverity.Error, "CASO_SISMICO", $"{sc.Name}: {e.Message}", []));
                }
            }

            return new ResultSet(version, model, states, messages);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            messages.Add(FromException(e, "Modal"));
            return new ResultSet(version, model, [], messages);
        }
    }

    /// <summary>Fração da massa que os modos precisam somar em cada direção do sismo (NBR 15421:2006, 10.1).</summary>
    internal const double SeismicMassRatio = 0.9;

    /// <summary>Teto de modos que o programa busca sozinho para o sismo.</summary>
    internal const int MaxSeismicModes = 300;

    /// <summary>Tempo que o programa gasta, no máximo, buscando modos a mais para o sismo.</summary>
    internal static readonly TimeSpan SeismicModesBudget = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Com caso sísmico e modos que somam menos de 90% da massa numa direção do sismo (NBR 15421:2006, 10.1), calcula de
    /// novo dobrando os modos até chegar lá, parando no teto de modos, no tempo (a próxima rodada estimada pelo dobro da
    /// anterior não cabe no que sobra) ou na memória (vetores do subespaço acima de um quarto da memória livre).
    /// </summary>
    internal static ModalResult MoreModesForSeismic(StructuralModel model, ModalResult r, ModalOptions options, List<ResultMessage> messages, CancellationToken cancel, TimeSpan? budget = null)
    {
        var directions = model.SeismicCases.SelectMany(sc => Enumerable.Range(0, 3).Where(d => sc.Factors[d] != 0)).Distinct().ToList();
        bool Short(ModalResult x) => directions.Any(d => x.Modes.Sum(m => m.MassRatio[d]) < SeismicMassRatio);
        if (directions.Count == 0 || !Short(r))
            return r;
        var first = r.Modes.Count;
        var dofs = 6.0 * Math.Max(1, model.Nodes.Count);
        var memory = 0.25 * GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        var stop = "";
        while (Short(r))
        {
            var next = Math.Min(Math.Min(2 * r.Modes.Count, MaxSeismicModes), (int)Math.Min(dofs, int.MaxValue));
            // O subespaço largo do ModalAnalysis guarda até 8·(modos + 8) vetores do tamanho dos graus de liberdade.
            if (next <= r.Modes.Count) { stop = "teto"; break; }
            if (8.0 * (next + 8) * dofs * sizeof(double) > memory) { stop = "memória"; break; }
            if (clock.Elapsed + 2 * last >= (budget ?? SeismicModesBudget)) { stop = "tempo"; break; }
            var started = clock.Elapsed;
            try
            {
                var more = ModalAnalysis.Run(model, next, cancel, null, options);
                if (more.Modes.Count <= r.Modes.Count) { stop = "teto"; break; }
                r = more;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                stop = "erro";
                break;
            }

            last = clock.Elapsed - started;
        }

        if (r.Modes.Count > first)
            messages.Add(new ResultMessage(MessageSeverity.Note, "ESPECTRO_MODOS_AUMENTADOS",
                $"Para o sismo, os modos subiram de {first} para {r.Modes.Count}, em busca dos 90% da massa da NBR 15421:2006 (10.1), em {clock.Elapsed.TotalSeconds:0} s{(stop.Length == 0 ? "" : $"; parou no limite de {stop}")}.", []));
        return r;
    }

    /// <summary>
    /// Flambagem linear com as configurações do projeto: o caso ou a combinação escolhida; sem escolha, a primeira
    /// combinação (ou o primeiro caso). Um estado por modo, com o fator λ.
    /// </summary>
    public static ResultSet RunBuckling(ModelDocument document, long version, CancellationToken cancel = default)
    {
        // Com uma barra por lado a flambagem não vê o modo dentro da barra (biapoiada dá 12·EI/L², 22% acima de Euler, e o
        // modo local de uma barra do pórtico pode nem aparecer). Só nesta análise, as barras de pórtico vão em 4 trechos
        // (0,05% em Euler); o documento não muda.
        var divided = document.Analysis.MemberDivisions < BucklingDivisions;
        if (divided)
            document = document with { Analysis = document.Analysis with { MemberDivisions = BucklingDivisions } };
        var (prepared, messages, canRun) = Prepare(document);
        if (divided)
            messages.Add(new ResultMessage(MessageSeverity.Note, "FLAMBAGEM_DIVISOES",
                $"Flambagem: cada barra de pórtico foi dividida em {BucklingDivisions} trechos só nesta análise, para pegar a flambagem dentro da barra. Entram a flexão, a torção e a flambagem lateral das barras; travamento que não está no modelo (laje, telha, mão-francesa) não conta. Barras de treliça e tirantes não flambam sozinhos no modelo. Com 4 trechos o fator da flambagem lateral de uma barra sai até 5% alto (1,5% com 8): para conferir, aumente as divisões por barra em Configuração > Análise.", []));
        if (!canRun)
            return new ResultSet(version, prepared, [], messages);
        var model = prepared!;
        var s = model.Analysis.Buckling;
        var combination = s.Combination is { } name ? model.Combinations.FirstOrDefault(c => c.Name == name) : null;
        var loadCase = s.Case ?? (combination is not null ? LoadCase.FromCombination(combination)
            : model.Combinations.Count > 0 ? LoadCase.FromCombination(model.Combinations[0]) : model.LoadCases[0]);
        try
        {
            var r = BucklingAnalysis.Run(model, loadCase, cancel, null, s.Modes);
            messages.AddRange(r.Diagnostics.Select(d => FromDiagnostic(MessageSeverity.Note, d, loadCase.Name)));
            if (HasCurvedShell(model))
                messages.Add(new ResultMessage(MessageSeverity.Warning, "FLAMBAGEM_CASCA_CURVA",
                    "Flambagem de casca curva: o fator vale para a casca de forma perfeita. Com as imperfeições da obra a carga real pode ser bem menor, sobretudo em cilindro comprimido e em cúpula sob pressão. Reduza o fator pela norma do tipo de estrutura ou refaça a conta com a forma imperfeita.", []));
            if (AsymmetricFrames(ModelBridge.ToModel(document)) is { Count: > 0 } odd)
                messages.Add(new ResultMessage(MessageSeverity.Warning, "FLAMBAGEM_SECAO_ASSIMETRICA",
                    $"Flambagem com barras de pórtico de seção sem dois eixos de simetria (cantoneira, Z, U, cartola): o modelo flete nos eixos principais, mas não acopla a torção pelo centro de torção. Se o modo for de uma dessas barras, o fator pode sair alto, até 1,7 vez na cantoneira dobrada, 2,4 no U e 6 na cartola (pilar biapoiado de 3 m, perfis do catálogo). A verificação da barra pela norma faz essa conta. Barras: {string.Join(", ", odd.Take(10))}{(odd.Count > 10 ? $" e mais {odd.Count - 10}" : "")}.",
                    [.. odd.Select(id => new EntityRef(EntityKind.Member, id))]));
            var states = r.Modes.Select(m => new ResultState($"Flambagem {m.Number}", ResultKind.Buckling, new ModeShapeState(m.Shape, model))
            {
                Mode = new ModeInfo(m.Number, m.Factor),
            }).ToList();
            return new ResultSet(version, model, states, messages);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            messages.Add(FromException(e, loadCase.Name));
            return new ResultSet(version, model, [], messages);
        }
    }

    /// <summary>
    /// Barras de pórtico (as de treliça não flambam sozinhas no modelo) com perfil de catálogo de eixos não principais
    /// (produto de inércia) ou centro de torção fora do centroide (mais de 2% da maior cota): números do documento.
    /// </summary>
    private static List<int> AsymmetricFrames(StructuralModel model)
    {
        var odd = new Dictionary<string, bool>();
        bool Odd(Section section)
        {
            if ((section.Profile?.Designation ?? section.Name) is not { } key)
                return false;
            if (odd.TryGetValue(key, out var known))
                return known;
            var p = ProfileCatalogs.FindAll(key).FirstOrDefault()?.Section.Properties;
            var size = p is null ? 0 : Math.Max(p.Width, p.Height);
            return odd[key] = p is not null && (Math.Abs(p.Ixy) > 1e-3 * (p.Ix + p.Iy)
                || Math.Abs((p.ShearCenterX ?? p.CentroidX) - p.CentroidX) > 0.02 * size || Math.Abs((p.ShearCenterY ?? p.CentroidY) - p.CentroidY) > 0.02 * size);
        }

        return [.. model.Members.Where(m => m.Behavior == MemberBehavior.Frame && Odd(m.Section)).Select(m => m.Id).Distinct().Order()];
    }

    /// <summary>
    /// Casca curva (silo, tanque, cúpula): elementos vizinhos com normais entre 0,5° e 35° uma da outra. Laje plana e
    /// paredes em ângulo reto ficam de fora. Sensibilidade à imperfeição: Cook, 3ª ed., cap. 14; Farshad, cap. 13.
    /// </summary>
    private static bool HasCurvedShell(StructuralModel model)
    {
        var (nearlyFlat, folded) = (Math.Cos(0.5 * Math.PI / 180), Math.Cos(35 * Math.PI / 180));
        var normals = new Dictionary<(int, int), Vector3>();
        foreach (var shell in model.Shells)
        {
            var normal = shell.LocalAxes().Z;
            for (var i = 0; i < shell.Nodes.Count; i++)
            {
                int a = shell.Nodes[i].Id, b = shell.Nodes[(i + 1) % shell.Nodes.Count].Id;
                if (!normals.TryAdd((Math.Min(a, b), Math.Max(a, b)), normal)
                    && Math.Abs(Vector3.Dot(normals[(Math.Min(a, b), Math.Max(a, b))], normal)) is var cos && cos < nearlyFlat && cos > folded)
                    return true;
            }
        }

        return false;
    }

    /// <summary>Trechos mínimos de cada barra de pórtico na flambagem.</summary>
    public const int BucklingDivisions = 4;

    /// <summary>Trechos mínimos de cada barra de pórtico nas combinações em 2ª ordem (P-Delta).</summary>
    public const int SecondOrderDivisions = 2;

    private static ResultMessage ToMessage(ModelIssue i) => i.Diagnostic.Code == "BARRAS_COMPOSTAS_POUCO_DIVIDIDAS"
        // O modelo de análise divide esses vãos (AnalysisModel.SubdivideComposite): fica a nota, não o aviso.
        ? new(MessageSeverity.Note, i.Diagnostic.Code, i.Message.Split(": a flecha")[0] + $": o cálculo divide cada vão em pelo menos {ModelValidator.MinimumEccentricPieces} trechos, com nós comuns.", i.Diagnostic.Entities)
        : new(i.Severity == IssueSeverity.Error ? MessageSeverity.Error : MessageSeverity.Warning, i.Diagnostic.Code, i.Message, i.Diagnostic.Entities);

    internal static ResultMessage FromDiagnostic(MessageSeverity severity, Diagnostic d, string state) =>
        new(d.Code is "MAL_CONDICIONADO" or "FLAMBAGEM_FATOR_NAO_CONFIRMADO" or "PDELTA_TIRANTES_MANTIDOS" && severity == MessageSeverity.Note ? MessageSeverity.Warning : severity, d.Code, $"{state}: {d.Message}", d.Entities);

    private const string SeismicNote =
        "espectro de resposta com os modos calculados (CQC nos modos; direções somadas pela regra do caso). Valores são máximos prováveis, sem sinal.";

    private const string OneWayCaseNote =
        "Com barras só de tração o caso sozinho pode não ter solução (diagonais frouxas); valem os resultados das combinações.";

    internal static ResultMessage FromException(Exception e, string state)
    {
        var d = e.GetDiagnostic();
        return new ResultMessage(MessageSeverity.Error, d.Code, $"{state}: {d.Message}", d.Entities);
    }
}

/// <summary>
/// Diz se a memória está apertada para resolver em paralelo: mais de 3/4 da máquina em uso e o que sobra não dá para
/// <paramref name="reserve"/> (bytes que os casos rodando juntos ocupam). Só a ocupação não basta: com outros programas
/// abertos ela passa de 3/4 e um modelo pequeno era calculado uma combinação por vez, com uma coleta completa em cada uma
/// (casa de 178 barras e 1 484 combinações: de 15 s para mais de 10 min).
/// </summary>
internal sealed class MemoryWatch(Func<long> reserve, Func<(long Load, long Available)>? read = null, Action? collect = null, Func<long>? clock = null)
{
    /// <summary>
    /// Memória (bytes) de um caso rodando, pela fatoração dele: quatro vezes ela (matriz, fatoração e frentes em montagem)
    /// mais 64 MB (medido em 30/12: casa com fatoração de 5 MB, ~60 MB por caso; prédio com 52 MB, ~230 MB).
    /// </summary>
    public static long PerSolve(long factor) => 4 * factor + (64L << 20);

    /// <summary>Intervalo mínimo (ms) entre as coletas completas pedidas aqui.</summary>
    public const long CollectEvery = 10_000;

    private readonly Func<(long Load, long Available)> _read = read ?? (() => GC.GetGCMemoryInfo() is var i ? (i.MemoryLoadBytes, i.TotalAvailableMemoryBytes) : default);
    private readonly Action _collect = collect ?? GC.Collect;
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private long? _collected;

    public bool Tight()
    {
        if (!Short())
            return false;
        // Os números são os da última coleta: uma nova pode mostrar que o aperto era memória já solta.
        if (_collected is { } at && _clock() - at < CollectEvery)
            return true;
        _collect();
        _collected = _clock();
        return Short();
    }

    private bool Short()
    {
        var (load, available) = _read();
        return load >= 0.75 * available && available - load < reserve();
    }
}

/// <summary>Deixa entrar um trabalho de cada vez enquanto <paramref name="tight"/> disser que a memória está apertada.</summary>
internal sealed class MemoryGate(Func<bool> tight)
{
    private int _running;

    public int Running => Volatile.Read(ref _running);

    public void Enter()
    {
        lock (this)
        {
            while (_running > 0 && tight())
                Monitor.Wait(this, 1000);
            _running++;
        }
    }

    public void Exit()
    {
        lock (this)
        {
            _running--;
            Monitor.PulseAll(this);
        }
    }
}
