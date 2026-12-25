using System.Collections.Immutable;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Perfil fora do catálogo pelas cotas, como o cadastro de perfis do usuário da tela (<see cref="UserProfiles"/>): entra
/// nos perfis do arquivo (formato 37) e passa a valer como seção nas outras operações. As propriedades saem das cotas
/// pelo mesmo cálculo dos catálogos; a proposta só repete as cotas que o usuário deu.
/// </summary>
/// <param name="Designacao">Nome do perfil (ex. U 140 x 50 x 2,25); não pode ser o de um perfil do catálogo.</param>
/// <param name="Forma">Formato do cadastro (U-dobrado, UE-dobrado, tubo-circular, I...).</param>
/// <param name="Cotas">Cotas em mm, com os nomes do cadastro (U-dobrado: bw, bf, t, ri).</param>
public sealed record ProfileOp(string Designacao, string Forma, IReadOnlyDictionary<string, double> Cotas) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var p = Build(d);
        var s = p.ToCoreSection();
        return [new($"perfil {p.Designation}", "—",
            $"{Forma}, {UserProfiles.Describe(Profile(), System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} mm (área {F(s.Area * 1e4)} cm², do catálogo pelas cotas)")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        Build(d);
        return new EditCommand("edit.userProfile", doc => doc with { ProfileDefinitions = doc.ProfileDefinitions.Add(UserProfiles.ToDefinition(Profile())) });
    }

    private UserProfile Profile() =>
        new((Designacao ?? "").Trim(), UserProfiles.Shapes.FirstOrDefault(s => Plain(s.Key) == Plain(Forma))?.Key ?? Forma ?? "",
            new Dictionary<string, double>(Cotas ?? new Dictionary<string, double>()), ProfileMaterial.Steel, null);

    private CatalogProfile Build(ModelDocument d)
    {
        if (UserProfiles.Shapes.All(s => Plain(s.Key) != Plain(Forma)))
            throw new ProposalException($"Forma \"{Forma}\" desconhecida: use {string.Join(", ", UserProfiles.Shapes.Select(s => s.Key))}.");
        var shape = UserProfiles.Shapes.First(s => Plain(s.Key) == Plain(Forma));
        var unknown = (Cotas ?? new Dictionary<string, double>()).Keys.Where(k => shape.Dimensions.All(x => x.Name != k)).ToList();
        if (unknown.Count > 0)
            throw new ProposalException($"Cota {string.Join(", ", unknown)} não existe em {shape.Key}: use {string.Join(", ", shape.Dimensions.Select(x => x.Name + (x.Optional ? " (opcional)" : "")))}, em mm.");
        if (d.SectionsInUse.Any(s => s.Name == Designacao?.Trim()))
            throw new ProposalException($"A seção \"{Designacao}\" já está no modelo.");
        var (profile, error) = UserProfiles.Build(Profile(), d.ProfileDefinitions.Select(x => x.Designation));
        return profile ?? throw new ProposalException(error!);
    }

    /// <summary>Seção de um perfil gravado no arquivo pela operação (ou que veio nele), ou nula.</summary>
    internal static Section? Section(ModelDocument d, string? name) =>
        d.ProfileDefinitions.FirstOrDefault(x => x.Designation == name?.Trim()) is { } def
        && UserProfiles.Build(UserProfiles.FromDefinition(def), [], _ => []).Profile is { } p
            ? p.ToCoreSection() with { Profile = new CatalogReference(UserProfiles.CatalogName, p.Designation) }
            : null;
}

/// <summary>
/// Critérios de projeto de barras de aço, os da janela Tipo de barra: comprimentos de flambagem ou K nos eixos locais,
/// travamentos da flambagem lateral (as duas mesas), flecha limite, tirante pré-tensionado e não verificar a flambagem.
/// Só os campos informados mudam; numa barra ligada a critério, o que muda vira ajuste dela.
/// </summary>
public sealed record SteelCriterionOp(IReadOnlyList<int> Barras, double? FlambagemY = null, double? FlambagemZ = null, double? Ky = null,
    double? Kz = null, double? Lb = null, IReadOnlyList<double>? Travamentos = null, double? Flecha = null, bool? PreTensionado = null,
    bool? SemFlambagem = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var designs = Designs(d);
        var parts = new List<string>();
        if (FlambagemY is { } ly) parts.Add($"flambagem em y {F(ly)} m");
        if (Ky is { } ky) parts.Add($"K em y {F(ky)}");
        if (FlambagemZ is { } lz) parts.Add($"flambagem em z {F(lz)} m");
        if (Kz is { } kz) parts.Add($"K em z {F(kz)}");
        if (Lb is { } lb) parts.Add($"L_b {F(lb)} m");
        if (Travamentos is { Count: > 0 } t) parts.Add($"travamentos em {string.Join("; ", t.Select(F))} m");
        if (Flecha is { } f) parts.Add($"flecha L/{F(f)}");
        if (PreTensionado is { } pt) parts.Add(pt ? "pré-tensionado (sem limite de esbeltez)" : "sem pré-tensão");
        if (SemFlambagem is { } sf) parts.Add(sf ? "sem verificar flambagem" : "verifica flambagem");
        return [new($"barras {Ranges(designs.Keys)}", "critério atual", string.Join(", ", parts))];
    }

    internal override EditCommand ToEdit(ModelDocument d) => MemberDesignEdits.Set(Designs(d));

    private Dictionary<int, (MemberDesign, SectionPlacement)> Designs(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("Informe as barras.");
        var missing = Barras.Where(id => !d.Members.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            throw new ProposalException($"Barras inexistentes: {Ranges(missing)}.");
        var notSteel = Barras.Where(id => d.Members[id].Material.Kind != MaterialKind.Steel).ToList();
        if (notSteel.Count > 0)
            throw new ProposalException($"Barras {Ranges(notSteel)} não são de aço.");
        if ((FlambagemY is not null && Ky is not null) || (FlambagemZ is not null && Kz is not null))
            throw new ProposalException("Informe o comprimento de flambagem ou o K de cada eixo, não os dois.");
        if (Lb is not null && Travamentos is not null)
            throw new ProposalException("Informe L_b ou as posições dos travamentos, não os dois.");
        if (new[] { FlambagemY, FlambagemZ, Ky, Kz, Lb, Flecha }.Any(v => v is { } x && !(x > 0 && double.IsFinite(x))))
            throw new ProposalException("Comprimentos, K e flecha precisam ser números positivos.");
        if (FlambagemY is null && FlambagemZ is null && Ky is null && Kz is null && Lb is null && Travamentos is null && Flecha is null
            && PreTensionado is null && SemFlambagem is null)
            throw new ProposalException("Nada a mudar: informe ao menos um critério.");

        var changes = new Dictionary<int, (MemberDesign, SectionPlacement)>();
        foreach (var id in Barras.Distinct())
        {
            var m = d.Members[id];
            var x = CriterionEdits.Effective(d, m);
            BucklingAxis? Axis(double? length, double? k, BucklingAxis? old) =>
                length is { } l ? BucklingAxis.WithLength(l) : k is { } f ? BucklingAxis.WithFactor(f) : old;
            FlangeBracing? flange = Lb is { } lb ? new FlangeBracing { UnbracedLength = lb }
                : Travamentos is { } t ? new FlangeBracing { BracePositions = t.ToList() } : null;
            x = x with
            {
                BucklingY = Axis(FlambagemY, Ky, x.BucklingY),
                BucklingZ = Axis(FlambagemZ, Kz, x.BucklingZ),
                LateralBuckling = flange is null ? x.LateralBuckling : (x.LateralBuckling ?? new LateralBuckling()) with { Top = flange, Bottom = flange },
                Deflection = Flecha is { } f ? (x.Deflection ?? new DeflectionLimits()) with { Total = new DeflectionLimit(f) } : x.Deflection,
                Pretensioned = PreTensionado ?? x.Pretensioned,
                SkipBuckling = SemFlambagem ?? x.SkipBuckling,
            };
            changes[id] = (x, m.Placement ?? new SectionPlacement());
        }

        if (MemberDesignEdits.Problems(d, changes) is { Count: > 0 } p)
            throw new ProposalException(string.Join(" ", p.Take(3)));
        return changes;
    }

    internal static string Ranges(IEnumerable<int> ids)
    {
        var list = ids.Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < list.Count;)
        {
            var j = i;
            while (j + 1 < list.Count && list[j + 1] == list[j] + 1)
                j++;
            parts.Add(j > i ? $"{list[i]} a {list[j]}" : $"{list[i]}");
            i = j + 1;
        }

        return string.Join(", ", parts);
    }
}

/// <summary>
/// Combinação escrita pelo usuário (a do memorial de quem fez a obra): nome e fator de cada caso. Fica do usuário, então
/// gerar_combinacoes a mantém; nome começando por ELS é de serviço, qualquer outro é último (a regra da tabela).
/// </summary>
public sealed record AddCombinationOp(string Nome, IReadOnlyDictionary<string, double> Fatores) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var terms = Terms(d);
        var kind = Nome.Trim().StartsWith("ELS", StringComparison.OrdinalIgnoreCase) ? "serviço" : "último";
        return [new($"combinação {Nome.Trim()}", "não existe",
            $"{string.Join(" + ", terms.Select(t => $"{F(t.Factor)}·{d.LoadCases.First(c => c.Key == t.CaseKey).Name}"))} (estado {kind})")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => PropertyEdits.AddCombination(Nome.Trim(), Terms(d));

    private ImmutableArray<CombinationTerm> Terms(ModelDocument d)
    {
        if (string.IsNullOrWhiteSpace(Nome))
            throw new ProposalException("Informe o nome da combinação.");
        if (d.Combinations.Any(c => string.Equals(c.Name, Nome.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new ProposalException($"Já existe a combinação {Nome.Trim()}.");
        if (Fatores is null || Fatores.Count == 0)
            throw new ProposalException("Informe os fatores: {\"nome do caso\": fator}.");
        var terms = ImmutableArray.CreateBuilder<CombinationTerm>();
        foreach (var (name, factor) in Fatores)
        {
            var c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new ProposalException($"O caso \"{name}\" não existe: {string.Join(", ", d.LoadCases.Select(x => x.Name))}.");
            if (!double.IsFinite(factor) || factor == 0)
                throw new ProposalException($"Fator de {name} precisa ser um número diferente de zero.");
            if (Math.Abs(factor) > 3)
                throw new ProposalException($"Fator {F(factor)} de {name} fora do que a NBR 8681 usa (até 1,5 nas ações e 1,0 nos ψ): confira.");
            terms.Add(new CombinationTerm(c.Key, factor));
        }

        return terms.ToImmutable();
    }
}
