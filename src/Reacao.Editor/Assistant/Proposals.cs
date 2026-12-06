using System.Globalization;
using System.Text.Json.Serialization;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Proposta recusada na validação: o texto diz o motivo, em português.</summary>
public sealed class ProposalException(string message) : Exception(message);

/// <summary>Uma linha da diferença mostrada na tela: o alvo, o valor de agora e o proposto.</summary>
public sealed record ProposalChange(string Alvo, string Antes, string Depois);

/// <summary>
/// Operação tipada de uma proposta do assistente (ADR 0091). Leva só dados de entrada (geometria, carga, escolha de
/// seção), nunca resultado nem verificação. Cada operação é um item que o usuário aprova ou recusa.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "tipo")]
[JsonDerivedType(typeof(AddNodeOp), "acrescentar_no")]
[JsonDerivedType(typeof(SetNodeOp), "mover_no")]
[JsonDerivedType(typeof(SetSectionOp), "trocar_secao")]
[JsonDerivedType(typeof(AddNodalLoadOp), "acrescentar_carga_nodal")]
public abstract record ProposalOperation
{
    /// <summary>Confere a operação contra o documento e descreve o que muda. Operação inválida lança <see cref="ProposalException"/>.</summary>
    public abstract IReadOnlyList<ProposalChange> Describe(ModelDocument d);

    /// <summary>A edição que aplica a operação (chamada só depois de <see cref="Describe"/> no mesmo documento).</summary>
    internal abstract EditCommand ToEdit(ModelDocument d);

    private protected static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private protected static void Finite(string what, params double[] values)
    {
        if (values.Any(v => !double.IsFinite(v)))
            throw new ProposalException($"{what}: valor que não é número finito.");
    }

    private protected static void NodesExist(ModelDocument d, IReadOnlyList<int> ids)
    {
        if (ids is null || ids.Count == 0)
            throw new ProposalException("A operação precisa de pelo menos um nó.");
        if (ids.Count > Proposal.MaxTargets)
            throw new ProposalException($"No máximo {Proposal.MaxTargets} alvos por operação.");
        foreach (var id in ids)
            if (!d.Nodes.ContainsKey(id))
                throw new ProposalException($"Não existe o nó {id}.");
    }
}

/// <summary>Acrescenta um nó nas coordenadas (m).</summary>
public sealed record AddNodeOp(double X, double Y, double Z) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Nó novo", X, Y, Z);
        return [new($"nó novo ({d.NextNodeId})", "—", $"({F(X)}; {F(Y)}; {F(Z)}) m")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => ModelEdits.AddNode(X, Y, Z);
}

/// <summary>Leva um nó existente para as coordenadas (m).</summary>
public sealed record SetNodeOp(int No, double X, double Y, double Z) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        NodesExist(d, [No]);
        Finite($"Nó {No}", X, Y, Z);
        var n = d.Nodes[No];
        return [new($"nó {No}", $"({F(n.X)}; {F(n.Y)}; {F(n.Z)}) m", $"({F(X)}; {F(Y)}; {F(Z)}) m")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => PropertyEdits.SetNodes([No], X, Y, Z);
}

/// <summary>Troca a seção das barras pela designação: uma já usada no modelo ou uma do catálogo.</summary>
public sealed record SetSectionOp(IReadOnlyList<int> Barras, string Secao) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("A troca de seção precisa de pelo menos uma barra.");
        if (Barras.Count > Proposal.MaxTargets)
            throw new ProposalException($"No máximo {Proposal.MaxTargets} alvos por operação.");
        foreach (var id in Barras)
            if (!d.Members.ContainsKey(id))
                throw new ProposalException($"Não existe a barra {id}.");
        _ = Resolve(d);
        return Barras.Distinct().Select(id => new ProposalChange($"barra {id}, seção", d.Members[id].Section.Name, Secao)).ToList();
    }

    internal override EditCommand ToEdit(ModelDocument d) => ModelEdits.SetSection(Barras.Distinct().ToList(), Resolve(d));

    private Section Resolve(ModelDocument d) =>
        d.SectionsInUse.FirstOrDefault(s => s.Name == Secao)
        ?? ProfileCatalogs.FindAll(Secao ?? "").FirstOrDefault()?.ToCoreSection()
        ?? throw new ProposalException($"Seção \"{Secao}\" não está no modelo nem no catálogo.");
}

/// <summary>Carga nodal (kN, kN·m, eixos globais) num caso existente, em cada nó.</summary>
public sealed record AddNodalLoadOp(string Caso, IReadOnlyList<int> Nos, double Fx, double Fy, double Fz,
    double Mx = 0, double My = 0, double Mz = 0) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Case(d);
        NodesExist(d, Nos);
        Finite("Carga nodal", Fx, Fy, Fz, Mx, My, Mz);
        if (new[] { Fx, Fy, Fz, Mx, My, Mz }.All(v => v == 0))
            throw new ProposalException("Carga nodal com todos os valores nulos.");
        var value = $"F = ({F(Fx)}; {F(Fy)}; {F(Fz)}) kN, M = ({F(Mx)}; {F(My)}; {F(Mz)}) kN·m";
        return Nos.Distinct().Select(id => new ProposalChange($"caso {c.Name}, nó {id}, carga nodal", "—", value)).ToList();
    }

    internal override EditCommand ToEdit(ModelDocument d) => LoadEdits.AddNodal(Case(d).Key, Nos.Distinct().ToList(), Fx, Fy, Fz, Mx, My, Mz);

    private LoadCaseEntry Case(ModelDocument d) =>
        d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, Caso, StringComparison.OrdinalIgnoreCase))
        ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\".");
}

/// <summary>Situação de uma proposta na caixa do App.</summary>
public enum ProposalStatus
{
    Pendente,
    Aplicada,
    AplicadaEmParte,
    Recusada,
    Desatualizada,
}

/// <summary>
/// Proposta do assistente (ADR 0091): operações com a diferença calculada no momento em que chegou. Fica pendente
/// no App até o usuário aprovar ou recusar; nada dela entra no modelo antes disso.
/// </summary>
public sealed class Proposal
{
    /// <summary>Limites contra pedidos grandes demais vindos do canal.</summary>
    public const int MaxOperations = 200, MaxTargets = 1000;

    internal Proposal(string id, string client, string justification, IReadOnlyList<ProposalOperation> operations,
        IReadOnlyList<IReadOnlyList<ProposalChange>> changes)
    {
        Id = id;
        Client = client;
        Justification = justification;
        Operations = operations;
        Changes = changes;
    }

    public string Id { get; }

    /// <summary>Nome do cliente de IA que fez a proposta.</summary>
    public string Client { get; }

    /// <summary>Por que o assistente propôs: o pedido do usuário de onde vêm os valores.</summary>
    public string Justification { get; }

    public IReadOnlyList<ProposalOperation> Operations { get; }

    /// <summary>Diferença de cada operação (mesma ordem), como estava quando a proposta chegou.</summary>
    public IReadOnlyList<IReadOnlyList<ProposalChange>> Changes { get; }

    /// <summary>O modelo como ficaria com todas as operações, sobre o documento de quando a proposta chegou. Não entra no histórico.</summary>
    public ModelDocument Preview { get; private init; } = null!;

    public ProposalStatus Status { get; internal set; } = ProposalStatus.Pendente;

    /// <summary>Índices das operações aplicadas.</summary>
    public IReadOnlyList<int> Applied { get; internal set; } = [];

    /// <summary>Valida as operações contra o documento e monta a proposta. Inválida lança <see cref="ProposalException"/>.</summary>
    public static Proposal Create(ModelDocument document, string client, string justification, IReadOnlyList<ProposalOperation> operations)
    {
        if (operations is null || operations.Count == 0)
            throw new ProposalException("A proposta não tem operações.");
        if (operations.Count > MaxOperations)
            throw new ProposalException($"No máximo {MaxOperations} operações por proposta.");
        if (operations.Any(o => o is null))
            throw new ProposalException("Operação vazia na proposta.");

        // Valida em sequência, como será aplicada: uma operação pode usar o nó criado pela anterior.
        var changes = new List<IReadOnlyList<ProposalChange>>();
        var d = document;
        for (var i = 0; i < operations.Count; i++)
        {
            try
            {
                changes.Add(operations[i].Describe(d));
                d = operations[i].ToEdit(d).Apply(d);
            }
            catch (ProposalException e)
            {
                throw new ProposalException($"Operação {i + 1}: {e.Message}");
            }
        }

        return new Proposal(Guid.NewGuid().ToString("N")[..12], string.IsNullOrWhiteSpace(client) ? "assistente" : client.Trim(),
            justification?.Trim() ?? "", operations, changes) { Preview = d };
    }

    /// <summary>
    /// Aplica as operações aprovadas como um passo só do desfazer, marcado como feito pelo assistente.
    /// Se o modelo mudou depois da proposta e uma operação aprovada não descreve mais a mesma diferença, nada é
    /// aplicado e a proposta fica desatualizada (o usuário vê a proposta velha, não a nova).
    /// </summary>
    public bool Apply(DocumentHistory history, IReadOnlyCollection<int> approved)
    {
        ArgumentNullException.ThrowIfNull(history);
        if (Status != ProposalStatus.Pendente)
            throw new InvalidOperationException("A proposta não está mais pendente.");
        if (history.InTransaction)
            throw new InvalidOperationException("Há uma edição em andamento; termine-a antes de aprovar.");
        var items = approved.Distinct().Order().ToList();
        if (items.Count == 0 || items.Any(i => i < 0 || i >= Operations.Count))
            throw new ArgumentException("Itens aprovados fora da proposta.", nameof(approved));

        // Reaplica em sequência e confere a diferença de cada item aprovado com a que o usuário viu.
        var d = history.Current;
        try
        {
            foreach (var i in items)
            {
                if (!Operations[i].Describe(d).SequenceEqual(Changes[i]))
                    throw new ProposalException("o modelo mudou depois da proposta");
                d = Operations[i].ToEdit(d).Apply(d);
            }
        }
        catch (Exception e) when (e is ProposalException or InvalidOperationException or KeyNotFoundException)
        {
            Status = ProposalStatus.Desatualizada;
            return false;
        }

        // Registro no arquivo (formato 8, ADR 0092): no mesmo passo, para o desfazer tirar a entrada junto.
        var entry = new AssistantEntry(DateTime.UtcNow, Client, Id, Justification,
            items.SelectMany(i => Changes[i]).Select(c => new AssistantChange(c.Alvo, c.Antes, c.Depois)).ToList());
        var result = d with { AssistantLog = d.AssistantLog.Add(entry) };
        var done = history.Execute(new EditCommand("edit.assistantProposal", _ => result, items.Count, Client)
        {
            Actor = EditActor.Assistant(Client, Id),
        });
        Applied = items;
        Status = items.Count == Operations.Count ? ProposalStatus.Aplicada : ProposalStatus.AplicadaEmParte;
        return done;
    }

    /// <summary>Recusa a proposta: nada entra no modelo nem no histórico.</summary>
    public void Reject()
    {
        if (Status != ProposalStatus.Pendente)
            throw new InvalidOperationException("A proposta não está mais pendente.");
        Status = ProposalStatus.Recusada;
    }
}
