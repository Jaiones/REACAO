using System.Runtime.CompilerServices;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Ligações do projeto inteiro pelo cálculo (as mesmas contas do quadro "Ligações do projeto" da janela de Ligações,
/// <see cref="ConnectionChoices"/>): <c>escolher</c> põe em cada encontro viga–apoio e em cada apoio sem ligação o tipo mais leve
/// que atende; <c>padronizar</c> faz o mesmo e junta os detalhes em poucos repetidos, com até <c>Folga</c> de peso a mais;
/// <c>refazer</c> troca, com o mesmo número, as ligações gravadas que não passam mais (depois de trocar perfis). Quem escolhe e
/// verifica é o Reacao.Connections; nada é gravado antes da aprovação.
/// </summary>
public sealed record ProjectConnectionsOp(string Modo = "escolher", double Folga = 0.10) : ProposalOperation
{
    // Escolher verifica todos os tipos em todos os encontros (dezenas de segundos): Describe, a conferência na aprovação e
    // ToEdit usam o mesmo resultado.
    private static readonly ConditionalWeakTable<ModelDocument, Dictionary<string, ConnectionProposal>> Cache = new();

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var p = Run(d);
        var old = d.Connections.ToDictionary(c => c.Id);
        var changes = p.Connections.Select(c => new ProposalChange($"ligação {c.Id} no nó {c.Node}",
            old.TryGetValue(c.Id, out var before) ? GenerateConnectionsOp.Kind(before) + " (não passa)" : "—",
            GenerateConnectionsOp.Kind(c) + (c.SupportingMember == 0 ? $": pilar {c.SupportedMember}" : $": barra {c.SupportedMember} na barra {c.SupportingMember}"))).ToList();
        changes.AddRange(p.Unresolved.Select(u => new ProposalChange($"nó {u.Node}, barra {u.Member}", "—", "fica sem ligação: " + u.Reason)));
        if (Mode(Modo) == "padronizar")
            changes.Add(new ProposalChange("detalhes diferentes", "—",
                $"{p.Connections.Select(ConnectionChoices.Detail).Where(x => x is not null).Distinct().Count()} (peso a mais até {Folga:P0} das ligações padronizadas)"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var p = Run(d);
        var fresh = p.Connections.Where(c => d.Connections.All(x => x.Id != c.Id)).ToList();
        var replaced = p.Connections.Where(c => d.Connections.Any(x => x.Id == c.Id)).ToList();
        return new EditCommand("edit.generateConnections", doc =>
        {
            doc = ConnectionEdits.AddAll(fresh).Apply(doc);
            foreach (var c in replaced)
                doc = ConnectionEdits.Replace(c).Apply(doc);
            return doc;
        }, p.Connections.Count);
    }

    private static string Mode(string? m) => ProposalNames.Plain(m ?? "") switch
    {
        "" or "escolher" or "propor" => "escolher",
        "padronizar" => "padronizar",
        "refazer" or "refazerpendentes" => "refazer",
        _ => throw new ProposalException($"Modo \"{m}\": use escolher, padronizar ou refazer."),
    };

    private ConnectionProposal Run(ModelDocument d)
    {
        var mode = Mode(Modo);
        if (!double.IsFinite(Folga) || Folga is < 0 or > 0.5)
            throw new ProposalException($"Folga {Folga}: é a fração de peso a mais aceita na padronização, entre 0 e 0,5 (0,10 = 10 %).");
        var key = mode + "|" + Folga.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var byDoc = Cache.GetOrCreateValue(d);
        lock (byDoc)
        {
            if (byDoc.TryGetValue(key, out var cached))
                return cached;
            var set = AssistantReports.Analyze(d);
            if (set.Model is not { } model || !set.States.Any(s => s.Kind == ResultKind.Combination))
                throw new ProposalException("O modelo não calcula ou não tem combinações: gere as combinações e confira as mensagens antes de escolher as ligações.");
            var forces = new ResultDesignForces(set);
            model = ModelBridge.ToModel(d); // barras inteiras, como a janela de Ligações (o modelo calculado divide as vigas sob a laje)
            var p = mode == "refazer" ? ConnectionChoices.Redo(model, forces, cancel: AssistantReports.Cancel.Value)
                : ConnectionChoices.Propose(model, forces, cancel: AssistantReports.Cancel.Value);
            if (mode == "padronizar")
                p = ConnectionChoices.Standardize(model, forces, p, Folga, AssistantReports.Cancel.Value);
            if (p.Connections.Count == 0 && p.Unresolved.Count == 0)
                throw new ProposalException(mode == "refazer"
                    ? "Todas as ligações gravadas passam: não há o que refazer."
                    : "Não há encontro nem apoio sem ligação: para trocar as que não passam, use o modo refazer.");
            return byDoc[key] = p;
        }
    }
}

/// <summary>
/// Passarela de pedestres em treliça (o gerador da tela, <see cref="GeneratorEdits.Walkway"/>): duas treliças de banzos
/// paralelos ao longo de X, afastadas <c>Largura</c> em Y, transversinas de piso, travessas de cima, contraventamento de planta,
/// apoios nos quatro cantos, caso permanente com o <c>Piso</c> (kN/m²), caso de multidão (<c>Multidao</c>, kN/m²) e a massa do
/// modal para a vibração. Seções vazias = as da galeria (tubos que atendem 12 m em 6 painéis). Medidas em m.
/// </summary>
public sealed record WalkwayOp(double Vao, int Paineis, double Altura, double Largura, string Material, string Modelo = "pratt",
    string? SecaoBanzo = null, string? SecaoDiagonal = null, string? SecaoTransversina = null, double Piso = 1, double Multidao = 5,
    double X = 0, double Y = 0, double Z = 0) : ProposalOperation
{
    // As seções da galeria da tela (GeneratorsViewModel), conferidas com a vibração em WalkwayGalleryTests.
    private const string Chord = "Tubo Ø 168,30 x 6,35", Web = "Tubo Ø 76,10 x 3,75", Floor = "Tubo Ø 114,30 x 6,35";

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var after = ToEdit(d).Apply(d);
        var made = after.Members.Values.Where(m => !d.Members.ContainsKey(m.Id)).ToList();
        return [.. made.GroupBy(m => (m.Section.Name, m.Design?.Role ?? MemberRole.Generic))
                .Select(g => new ProposalChange($"{g.Count()} barras novas ({Name(g.Key.Item2)})", "—", $"{g.Key.Name}, {Label(ResolveMaterial(d, Material))}")),
            new ProposalChange("passarela", "—", $"vão {F(Vao)} m em {Paineis} painéis, altura {F(Altura)} m, largura {F(Largura)} m, {Plain(Modelo)}"),
            new ProposalChange("casos", "—", $"permanente com piso {F(Piso)} kN/m², multidão {F(Multidao)} kN/m² e massa do modal G + 0,1·Q (NBR 8800 Anexo I)"),
            .. LongLines(made.Select(m => (new Vec3(m.Start.X, m.Start.Y, m.Start.Z), new Vec3(m.End.X, m.End.Y, m.End.Z))))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        Finite("Origem da passarela", X, Y, Z);
        if (!double.IsFinite(Piso) || !double.IsFinite(Multidao) || Piso < 0 || Multidao < 0)
            throw new ProposalException("Piso e multidão são cargas em kN/m², positivas.");
        var pattern = Plain(Modelo) switch
        {
            "pratt" => TrussPattern.Pratt,
            "howe" => TrussPattern.Howe,
            "warren" => TrussPattern.Warren,
            _ => throw new ProposalException($"Modelo \"{Modelo}\": use pratt, howe ou warren."),
        };
        return Checked(() => GeneratorEdits.Walkway(new Vec3(X, Y, Z), pattern, Vao, Paineis, Altura, Largura,
            ResolveSection(d, SecaoBanzo ?? Chord), ResolveSection(d, SecaoDiagonal ?? Web), ResolveSection(d, SecaoTransversina ?? Floor),
            ResolveMaterial(d, Material), Piso, Multidao));
    }

}
