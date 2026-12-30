using System.Collections.Immutable;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Caso de carga novo, vazio, com a natureza da NBR 8681 (<c>permanente</c>, <c>variavel</c>, <c>vento</c>,
/// <c>temperatura</c>, <c>excepcional</c>, <c>sismo</c>) e o peso próprio quando <c>PesoProprio</c>. Os γ e ψ ficam
/// com a norma: classe própria do caso exige o nível avançado dos critérios, que é escolha do usuário na tela.
/// </summary>
public sealed record AddLoadCaseOp(string Nome, string Natureza, bool PesoProprio = false) : ProposalOperation
{
    private static readonly Dictionary<string, LoadNature> Natures = new()
    {
        ["permanente"] = LoadNature.Permanent,
        ["variavel"] = LoadNature.Variable,
        ["vento"] = LoadNature.Wind,
        ["temperatura"] = LoadNature.Temperature,
        ["excepcional"] = LoadNature.Exceptional,
        ["sismo"] = LoadNature.Seismic,
        // como o engenheiro diz: a natureza é a mesma, só muda a palavra
        ["sobrecarga"] = LoadNature.Variable,
        ["acidental"] = LoadNature.Variable,
        ["cargaacidental"] = LoadNature.Variable,
        ["uso"] = LoadNature.Variable,
        ["pesoproprio"] = LoadNature.Permanent,
        ["sismica"] = LoadNature.Seismic,
        ["termica"] = LoadNature.Temperature,
    };

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Check(d);
        var text = Plain(Natureza) + (PesoProprio ? ", com peso próprio" : "");
        return [new ProposalChange($"caso {Nome}", "—", text)];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var nature = Check(d);
        return new EditCommand("edit.addLoadCase", doc => doc with
        {
            LoadCases = doc.LoadCases.Add(new LoadCaseEntry(doc.NextLoadCaseKey, Nome.Trim(), PesoProprio, 1.0, ImmutableList<object>.Empty)
            {
                Nature = nature,
            }),
            NextLoadCaseKey = doc.NextLoadCaseKey + 1,
        }, Nome.Trim());
    }

    private LoadNature Check(ModelDocument d)
    {
        if (string.IsNullOrWhiteSpace(Nome))
            throw new ProposalException("Dê um nome ao caso.");
        if (d.LoadCases.Any(c => string.Equals(c.Name, Nome.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new ProposalException($"Já existe o caso \"{Nome}\".");
        if (!Natures.TryGetValue(Plain(Natureza ?? ""), out var nature))
            throw new ProposalException($"Natureza \"{Natureza}\" desconhecida. Use: {string.Join(", ", Natures.Keys.Take(6))}.");
        if (PesoProprio && nature != LoadNature.Permanent)
            throw new ProposalException("O peso próprio só entra num caso permanente.");
        return nature;
    }
}

/// <summary>
/// Carga uniforme (kN/m) em barras, num caso que já existe. <c>Direcao</c>: <c>X</c>, <c>Y</c> ou <c>Z</c> globais
/// (Z para cima: a gravidade é negativa) ou <c>x</c>, <c>y</c>, <c>z</c> locais da barra.
/// </summary>
public sealed record AddMemberLoadOp(string Caso, IReadOnlyList<int> Barras, double Valor, string Direcao = "Z") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (c, direction) = Check(d);
        var axis = direction is LoadDirection.GlobalX or LoadDirection.GlobalY or LoadDirection.GlobalZ ? "global" : "local";
        return [.. Barras.Distinct().Select(id => new ProposalChange($"caso {c.Name}, barra {id}, carga distribuída", "—",
            $"{F(Valor)} kN/m em {Direcao} {axis}" + (Math.Abs(Valor) > 200 ? " (valor alto para kN/m: confira se não veio em N/m ou kgf/m)"
                : Valor != 0 && Math.Abs(Valor) < 0.01 ? " (valor baixo para kN/m: confira se não veio em kN/cm ou MN/m)" : "")
            + (direction == LoadDirection.GlobalZ ? UpwardWarning(c, Valor) : "")))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (c, direction) = Check(d);
        return DrawEdits.AddMemberLoads(c.Key, [.. Barras.Distinct()], direction, Valor);
    }

    private (LoadCaseEntry Case, LoadDirection Direction) Check(ModelDocument d)
    {
        var c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, Caso, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\". Crie antes com acrescentar_caso.");
        if (Barras is not { Count: > 0 })
            throw new ProposalException("Informe as barras.");
        foreach (var id in Barras)
        {
            if (!d.Members.ContainsKey(id))
                throw new ProposalException($"A barra {id} não existe.");
        }

        Finite("Carga distribuída", Valor);
        if (Valor == 0)
            throw new ProposalException("Carga distribuída nula.");
        var direction = Direcao switch
        {
            "X" => LoadDirection.GlobalX,
            "Y" => LoadDirection.GlobalY,
            "Z" => LoadDirection.GlobalZ,
            "x" => LoadDirection.LocalX,
            "y" => LoadDirection.LocalY,
            "z" => LoadDirection.LocalZ,
            _ when Direcao.TrimStart().StartsWith('-') || Direcao.TrimStart().StartsWith('+') =>
                throw new ProposalException($"Direção \"{Direcao}\" sem sinal: use X, Y ou Z (globais) ou x, y, z (locais); o sentido vem do sinal do valor (peso é Z com valor negativo)."),
            _ => throw new ProposalException($"Direção \"{Direcao}\" desconhecida. Use X, Y ou Z globais ou x, y, z locais."),
        };
        return (c, direction);
    }
}

/// <summary>
/// Combinações pela NBR 8681:2025 com os critérios do projeto (ou os padrões da norma), como o botão Gerar da tabela de
/// combinações: troca as geradas antes e mantém as do usuário. Os coeficientes são da norma, nunca do assistente.
/// </summary>
public sealed record GenerateCombinationsOp : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var entries = Generate(CombinationEdits.Arrange(d));
        var before = d.Combinations.Count(c => c.Kind != CombinationKind.User);
        return [new ProposalChange("combinações da NBR 8681", $"{before} gerada(s)",
            $"{entries.Count}: " + string.Join("; ", entries.Take(4).Select(e => $"{e.Name} = {e.Description}")) + (entries.Count > 4 ? "; …" : ""))];
    }

    internal override EditCommand ToEdit(ModelDocument d) => CombinationEdits.Generate(d).Edit ?? PropertyEdits.ReplaceGenerated(Generate(d));

    private static List<CombinationEntry> Generate(ModelDocument d)
    {
        if (d.LoadCases.Count == 0)
            throw new ProposalException("O modelo não tem casos de carga.");
        var model = ModelBridge.ToModel(d);
        var rules = Nbr8681.Edition2025;
        var set = rules.Generate(model, model.Criteria ?? rules.NewCriteria());
        if (set.HasErrors)
            throw new ProposalException("A NBR 8681 não gerou combinações: " + string.Join(" · ", set.Issues.Select(i => i.Message).Distinct().Take(6)));
        if (set.Combinations.Count == 0)
            throw new ProposalException("Nenhuma combinação gerada: dê a natureza aos casos (permanente, variável, vento...).");
        var keys = d.LoadCases.Select(c => c.Key).ToList();
        var index = new Dictionary<LoadCase, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < model.LoadCases.Count; i++)
            index[model.LoadCases[i]] = i;
        return [.. set.Combinations.Select(g => new CombinationEntry(g.Name,
                g.Terms.Select(t => new CombinationTerm(keys[index[t.Case]], t.Factor)).ToImmutableArray())
            { Kind = g.Kind, Description = g.Description })];
    }
}
