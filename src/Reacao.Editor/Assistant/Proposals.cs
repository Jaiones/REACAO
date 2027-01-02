using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

/// <summary>Proposta recusada na validação: o texto diz o motivo, em português.</summary>
public sealed class ProposalException(string message)
    : Exception(ProposalNames.WithGuess(System.Text.RegularExpressions.Regex.Replace(message, @" \(Parameter '[^']*'\)", "")));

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
[JsonDerivedType(typeof(AddMemberOp), "acrescentar_barra")]
[JsonDerivedType(typeof(SetSupportOp), "definir_apoio")]
[JsonDerivedType(typeof(PlaneFrameOp), "gerar_portico")]
[JsonDerivedType(typeof(ShedOp), "gerar_galpao")]
[JsonDerivedType(typeof(TrussOp), "gerar_trelica")]
[JsonDerivedType(typeof(SpaceFrameOp), "gerar_portico_espacial")]
[JsonDerivedType(typeof(SteelBuildingOp), "gerar_predio_aco")]
[JsonDerivedType(typeof(PanelLoadOp), "carga_pano")]
[JsonDerivedType(typeof(SlabTendonOp), "cabo_laje")]
[JsonDerivedType(typeof(GridOp), "gerar_grelha")]
[JsonDerivedType(typeof(WindOp), "gerar_vento")]
[JsonDerivedType(typeof(AlterMembersOp), "alterar_barras")]
[JsonDerivedType(typeof(ImperfectionOp), "definir_imperfeicao")]
[JsonDerivedType(typeof(SeismicCaseOp), "acrescentar_caso_sismico")]
[JsonDerivedType(typeof(ImportCsvOp), "importar_csv")]
[JsonDerivedType(typeof(PlateOp), "acrescentar_placa")]
[JsonDerivedType(typeof(CaseColorOp), "cor_caso")]
[JsonDerivedType(typeof(ConnectionOp), "acrescentar_ligacao")]
[JsonDerivedType(typeof(SlabSystemOp), "tipo_laje")]
[JsonDerivedType(typeof(MemberGroupOp), "agrupar_barras")]
[JsonDerivedType(typeof(PieceOp), "unir_peca")]
[JsonDerivedType(typeof(GenerateConnectionsOp), "gerar_ligacoes")]
[JsonDerivedType(typeof(ConnectionTemplateOp), "modelo_ligacao")]
[JsonDerivedType(typeof(FoundationOp), "fundacao")]
[JsonDerivedType(typeof(ReinforcementOp), "armadura")]
[JsonDerivedType(typeof(TimberCriterionOp), "criterio_madeira")]
[JsonDerivedType(typeof(ConcreteCriteriaOp), "criterio_concreto")]
[JsonDerivedType(typeof(AddLoadCaseOp), "acrescentar_caso")]
[JsonDerivedType(typeof(AddMemberLoadOp), "acrescentar_carga_barra")]
[JsonDerivedType(typeof(WallLoadsOp), "cargas_parede")]
[JsonDerivedType(typeof(StairOp), "escada")]
[JsonDerivedType(typeof(RemoveStairOp), "remover_escada")]
[JsonDerivedType(typeof(GenerateCombinationsOp), "gerar_combinacoes")]
[JsonDerivedType(typeof(OpeningOp), "abertura")]
[JsonDerivedType(typeof(PlateLoadOp), "carga_laje")]
[JsonDerivedType(typeof(LibraryLoadOp), "carga_biblioteca")]
[JsonDerivedType(typeof(PanelOp), "acrescentar_pano")]
[JsonDerivedType(typeof(ReservoirLoadOp), "reservatorio")]
[JsonDerivedType(typeof(SlabReinforcementOp), "armadura_laje")]
[JsonDerivedType(typeof(OptimizeOp), "dimensionar_aco")]
[JsonDerivedType(typeof(DynamicWindOp), "vento_dinamico")]
[JsonDerivedType(typeof(MemberWindOp), "vento_barras")]
[JsonDerivedType(typeof(ProfileOp), "perfil")]
[JsonDerivedType(typeof(SteelCriterionOp), "criterio_aco")]
[JsonDerivedType(typeof(CompositeBeamOp), "viga_mista")]
[JsonDerivedType(typeof(DiaphragmOp), "diafragma")]
[JsonDerivedType(typeof(AddCombinationOp), "acrescentar_combinacao")]
[JsonDerivedType(typeof(TowerOp), "gerar_torre")]
[JsonDerivedType(typeof(PolarCopyOp), "copia_polar")]
[JsonDerivedType(typeof(LoadReductionOp), "pisos_reducao")]
[JsonDerivedType(typeof(VehicleImpactOp), "choque_veiculo")]
[JsonDerivedType(typeof(WallPressureOp), "empuxo_parede")]
[JsonDerivedType(typeof(PartitionLoadOp), "divisorias")]
[JsonDerivedType(typeof(BarrierLoadOp), "guarda_corpo")]
[JsonDerivedType(typeof(RoofPointLoadOp), "concentrada_cobertura")]
[JsonDerivedType(typeof(RemoveOp), "remover")]
[JsonDerivedType(typeof(ProjectConnectionsOp), "ligacoes_projeto")]
[JsonDerivedType(typeof(WalkwayOp), "gerar_passarela")]
[JsonDerivedType(typeof(SecondOrderOp), "segunda_ordem")]
[JsonDerivedType(typeof(SizeFootingsOp), "dimensionar_sapatas")]
[JsonDerivedType(typeof(FloorVibrationOp), "vibracao_piso")]
[JsonDerivedType(typeof(UnderlayOp), "mascara")]
public abstract record ProposalOperation
{
    /// <summary>Confere a operação contra o documento e descreve o que muda. Operação inválida lança <see cref="ProposalException"/>.</summary>
    public abstract IReadOnlyList<ProposalChange> Describe(ModelDocument d);

    /// <summary>A edição que aplica a operação (chamada só depois de <see cref="Describe"/> no mesmo documento).</summary>
    internal abstract EditCommand ToEdit(ModelDocument d);

    private protected static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Aviso para a diferença quando alguma medida passa de 1 km: o mais comum é o valor ter vindo em mm ou cm.</summary>
    private protected static string LengthWarning(params double[] meters) =>
        meters.Any(v => Math.Abs(v) > 1000) ? " (medida acima de 1 km: confira se não veio em mm ou cm)" : "";

    /// <summary>Aviso para uma barra só: 5 m digitados em cm dão 500 m, abaixo do limite de 1 km das coordenadas.</summary>
    private protected static string MemberLengthWarning(double meters) =>
        meters > 1000 ? LengthWarning(meters) : meters > 100 ? " (barra com mais de 100 m: confira se não veio em cm)" : "";

    /// <summary>
    /// Recusa medida em metros grande demais para o que ela é (ϕ 12,5 "m", sapata de 180 m): o mais comum é ter vindo em
    /// mm ou cm. O cliente converte e mostra a conversão.
    /// </summary>
    private protected static void Small(string what, double meters, double max, string unit)
    {
        if (Math.Abs(meters) > max)
            throw new ProposalException($"{what} {F(meters)} m: parece ter vindo em {unit} ({F(meters)} {unit} = {F(meters / (unit == "mm" ? 1000 : 100))} m). " +
                "Escreva em metros e mostre a conversão na justificativa.");
    }

    /// <summary>
    /// Aviso de carga para cima num caso permanente ou variável: o peso é negativo em Z, e "1 kN/m² de revestimento"
    /// transcrito como +1 levantaria a laje. Vento, sismo e temperatura podem levantar; lá não avisa.
    /// </summary>
    private protected static string UpwardWarning(LoadCaseEntry c, double vertical) =>
        vertical > 0 && c.Nature is LoadNature.Permanent or LoadNature.Variable or LoadNature.Unspecified
            ? " (para cima num caso de gravidade: o peso é negativo em Z; confira se o sinal não veio trocado)" : "";

    private protected static void Finite(string what, params double[] values)
    {
        if (values.Any(v => !double.IsFinite(v)))
            throw new ProposalException($"{what}: valor que não é número finito.");
    }

    private protected static bool AlongY(string? direcao) => direcao?.Trim().ToUpperInvariant() switch
    {
        "X" => false,
        "Y" => true,
        _ => throw new ProposalException($"Direção \"{direcao}\" desconhecida: use X ou Y."),
    };

    /// <summary>Diferença de um gerador de pilares e vigas: uma linha por barra e uma por apoio.</summary>
    private protected static IReadOnlyList<ProposalChange> DescribeFrame(IReadOnlyList<GeneratorEdits.Line> lines, IEnumerable<Vec3> supports,
        string column, string beam, string material, string support) =>
        lines.Select(l => new ProposalChange($"{(l.IsColumn ? "pilar" : "viga")} novo {P(l.Start)} → {P(l.End)} m", "—",
                $"{(l.IsColumn ? column : beam)}, {material}"))
            .Concat(supports.Select(p => new ProposalChange($"base {P(p)} m, apoio", "—", support)))
            .Concat(LongLines(lines.Select(l => (l.Start, l.End))))
            .ToList();

    /// <summary>Observação da diferença quando o gerador faz barra de mais de 100 m: vão ou altura em cm.</summary>
    private protected static IEnumerable<ProposalChange> LongLines(IEnumerable<(Vec3 Start, Vec3 End)> lines)
    {
        var lengths = lines.Select(l => Math.Sqrt(Math.Pow(l.End.X - l.Start.X, 2) + Math.Pow(l.End.Y - l.Start.Y, 2) + Math.Pow(l.End.Z - l.Start.Z, 2))).ToList();
        if (lengths.Any(x => x is > 100 and <= 1000))
            yield return new ProposalChange("observação", "—", "barra com mais de 100 m: confira se os vãos e as alturas não vieram em cm");
        // Barra de poucos centímetros num gerador é número de painéis ou divisões a mais, ou vão em m que era mm.
        if (lengths.Count > 0 && lengths.Min() < 0.1)
            yield return new ProposalChange("observação", "—",
                $"barra de {F(Math.Round(lengths.Min() * 100, 1))} cm: confirme com o usuário o número de painéis ou divisões e a unidade antes de aprovar");
    }

    /// <summary>Erro de medida do gerador vira erro da proposta, com a mesma mensagem.</summary>
    private protected static T Checked<T>(Func<T> generate)
    {
        try
        {
            return generate();
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }

    private protected static string P(Vec3 p) => $"({F(p.X)}; {F(p.Y)}; {F(p.Z)})";

    /// <summary>Seção pela designação: uma já usada no modelo ou uma do catálogo.</summary>
    private protected static Section ResolveSection(ModelDocument d, string? name) =>
        d.SectionsInUse.FirstOrDefault(s => s.Name == name)
        ?? ProfileCatalogs.FindAll(name ?? "").FirstOrDefault()?.ToCoreSection()
        ?? ProfileOp.Section(d, name)
        ?? (EngineerSpelling(name) is { } catalog ? ProfileCatalogs.FindAll(catalog).FirstOrDefault()?.ToCoreSection() : null)
        ?? throw new ProposalException(string.IsNullOrWhiteSpace(name)
            ? "Falta a seção: pergunte ao usuário qual perfil usar (o dimensionar_aco troca depois pelo mais leve que atende)."
            : $"Seção \"{name}\" não está no modelo nem no catálogo.{SectionGuess(name)} Um perfil fora do catálogo entra antes pela operação perfil; se o usuário não deu a designação, pergunte qual perfil.");

    /// <summary>
    /// Designação como o engenheiro escreve, levada à do catálogo quando só há uma leitura: "20x40" é o retângulo
    /// "Ret 20x40" (cm) e a cantoneira de abas iguais "L 50 x 50 x 5" é a "L 50 x 5". A diferença mostra o nome do catálogo.
    /// </summary>
    private static string? EngineerSpelling(string? name)
    {
        if (name is null)
            return null;
        if (System.Text.RegularExpressions.Regex.Match(name, @"^\s*(\d+(?:[.,]\d+)?)\s*[xX×]\s*(\d+(?:[.,]\d+)?)\s*$") is { Success: true } r)
            return $"Ret {r.Groups[1].Value}x{r.Groups[2].Value}";
        if (System.Text.RegularExpressions.Regex.Match(name, @"^\s*L\s*(\d+(?:[.,]\d+)?)\s*[xX×]\s*(\d+(?:[.,]\d+)?)\s*[xX×]\s*(\d+(?:[.,]\d+)?)\s*$") is { Success: true } l
            && l.Groups[1].Value == l.Groups[2].Value)
            return $"L {l.Groups[1].Value} x {l.Groups[3].Value}";
        return null;
    }

    /// <summary>
    /// Perfis do catálogo da mesma família e da mesma primeira medida ("L 50 x 50 x 5": os L 50), os mais parecidos
    /// primeiro. O engenheiro escreve a cantoneira com as duas abas e o catálogo a guarda com uma; o cliente pergunta qual.
    /// </summary>
    private static string SectionGuess(string name)
    {
        // "20x40" do engenheiro de concreto: o retângulo do catálogo é "Ret 20x40" (cm)
        if (System.Text.RegularExpressions.Regex.Match(name, @"^\s*(\d+(?:[.,]\d+)?)\s*[xX×]\s*(\d+(?:[.,]\d+)?)\s*$") is { Success: true } r)
            return $" Seção retangular se escreve \"Ret {r.Groups[1].Value}x{r.Groups[2].Value}\" (base x altura em cm).";
        var head = System.Text.RegularExpressions.Regex.Match(ProposalNames.Plain(name), @"^\d*[a-z]+\d+");
        if (!head.Success)
            return "";
        var near = ProposalNames.Closest(name, ProfileCatalogs.WithUser.SelectMany(c => c.Profiles).Select(p => p.Designation)
            .Where(x => ProposalNames.Plain(x).StartsWith(head.Value, StringComparison.Ordinal) && !char.IsDigit(ProposalNames.Plain(x).ElementAtOrDefault(head.Value.Length))), 5);
        return near.Count == 0 ? "" : $" Os mais parecidos no catálogo: {string.Join(", ", near)}. Pergunte ao usuário qual é.";
    }

    /// <summary>Seção simples pela designação ou composta pelo catálogo; uma das duas, nunca as duas.</summary>
    private protected static Section ResolveSection(ModelDocument d, string? name, CompositeSpec? composite) => composite switch
    {
        null => ResolveSection(d, name),
        _ when !string.IsNullOrWhiteSpace(name) => throw new ProposalException("Informe secao ou composta, não as duas."),
        _ => composite.Build(),
    };

    /// <summary>Material pelo nome: um já usado no modelo ou um aço do catálogo.</summary>
    /// <summary>Nome do material como o usuário vê na diferença: o pré-moldado leva o sufixo, porque o nome é o da classe.</summary>
    private protected static string Label(Material m) => m.Kind == MaterialKind.PrecastConcrete && !m.Name.Contains("pré-moldado", StringComparison.OrdinalIgnoreCase) ? $"{m.Name} pré-moldado" : m.Name;

    private protected static Material ResolveMaterial(ModelDocument d, string? name)
    {
        // Pelo rótulo, não só pelo nome: "C30" não pode achar o C30 pré-moldado do modelo (os dois se chamam C30).
        if (d.MaterialsInUse.FirstOrDefault(m => Plain(Label(m)) == Plain(name)) is { } inUse)
            return inUse;
        if (ConcreteFrom(name) is { } concrete)
            return d.MaterialsInUse.FirstOrDefault(m => m == concrete) ?? concrete;
        if (TimberFrom(name) is { } timber)
            return d.MaterialsInUse.FirstOrDefault(m => m == timber) ?? timber;
        return SteelGrades.Find(name ?? "")?.ToCoreMaterial()
            ?? throw new ProposalException($"Material \"{name}\" não está no modelo nem no catálogo (aço como MR250 ou A572-50; concreto como C30 ou C30 pré-moldado; madeira como D30 G=750 MPa). Se o usuário não disse qual, pergunte.");
    }

    /// <summary>
    /// Concreto do catálogo pela classe (C20, C30...): moldado no local, ou pré-moldado com o sufixo "pré-moldado" ou "pm"
    /// (C30 pré-moldado). O pré-moldado muda só o tipo do material (ADR 0049), não rigidez, peso nem massa.
    /// </summary>
    private static Material? ConcreteFrom(string? name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(Plain(name), @"^c\s*(\d+(?:[.,]\d+)?)\s*(pre-?moldado|premoldado|pm)?$");
        if (!m.Success)
            return null;
        try
        {
            return Concrete.FromFck(double.Parse(m.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture))
                .ToCoreMaterial(precast: m.Groups[2].Success);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException($"Concreto \"{name}\": {e.Message}");
        }
    }

    /// <summary>
    /// Madeira pela classe da NBR 7190-1:2022 (D20 a D60) e o G dado pelo engenheiro ("D30 G=750 MPa"; GPa também vale): o
    /// catálogo não presume relação entre E e G, então a classe sozinha é recusada com o formato pedido.
    /// </summary>
    private static Material? TimberFrom(string? name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(Plain(name), @"^(d\s*\d+)\s*(?:,?\s*g\s*=?\s*(\d+(?:[.,]\d+)?)\s*(mpa|gpa)?)?$");
        if (!m.Success)
            return null;
        var timber = TimberClasses.Find(m.Groups[1].Value.Replace(" ", ""))
            ?? throw new ProposalException($"Madeira \"{name}\": classes do catálogo {string.Join(", ", TimberClasses.All.Select(c => c.Name))} (NBR 7190-1:2022).");
        if (!m.Groups[2].Success)
            throw new ProposalException($"Madeira {timber.Name}: informe o G dado pelo engenheiro, como \"{timber.Name} G=750 MPa\"; o Reação não presume G.");
        var g = double.Parse(m.Groups[2].Value.Replace(',', '.'), CultureInfo.InvariantCulture) * (m.Groups[3].Value == "gpa" ? 1e6 : 1e3);
        try
        {
            return timber.ToCoreMaterial(g);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException($"Madeira \"{name}\": {e.Message}");
        }
    }

    /// <summary>Tipo de barra pelo nome: portico, trelica, contraventamento (só tração) ou escora (só compressão).</summary>
    private protected static MemberKind? Kind(string? name) => Plain(name) switch
    {
        null or "" => null,
        "portico" => MemberKind.Frame,
        "trelica" => MemberKind.Truss,
        "contraventamento" => MemberKind.Bracing,
        "escora" => MemberKind.Strut,
        _ => throw new ProposalException($"Tipo de barra \"{name}\" desconhecido: use portico, trelica, contraventamento ou escora."),
    };

    /// <summary>Função da barra pelo nome: generica, pilar (ou poste), viga, diagonal, terca ou tirante.</summary>
    private protected static MemberRole? Role(string? name) => Plain(name) switch
    {
        null or "" => null,
        "generica" => MemberRole.Generic,
        "pilar" or "poste" => MemberRole.Column,
        "viga" => MemberRole.Beam,
        "diagonal" => MemberRole.Brace,
        "terca" => MemberRole.Purlin,
        "tirante" => MemberRole.Tie,
        _ => throw new ProposalException($"Função \"{name}\" desconhecida: use generica, pilar, viga, diagonal, terca ou tirante."),
    };

    private protected static string Name(MemberKind? k) => k switch
    {
        MemberKind.Frame => "pórtico",
        MemberKind.Truss => "treliça",
        MemberKind.Bracing => "contraventamento",
        MemberKind.Strut => "escora",
        _ => "personalizado",
    };

    private protected static string Name(MemberRole r) => r switch
    {
        MemberRole.Column => "pilar",
        MemberRole.Beam => "viga",
        MemberRole.Brace => "diagonal",
        MemberRole.Purlin => "terça",
        MemberRole.Tie => "tirante",
        _ => "genérica",
    };

    /// <summary>Rotação do perfil em graus (como se fala) para radianos (como o núcleo guarda).</summary>
    private protected static double? Radians(double? degrees)
    {
        if (degrees is { } g && !double.IsFinite(g))
            throw new ProposalException("Rotação do perfil: valor que não é número finito.");
        return degrees * Math.PI / 180;
    }

    private protected static string Degrees(double radians) => F(radians * 180 / Math.PI) + "°";

    /// <summary>Aplica a função da barra (hipótese de verificação) mantendo o resto do projeto e a disposição da barra.</summary>
    private protected static EditCommand SetRole(IReadOnlyCollection<int> ids, MemberRole role) =>
        new("edit.memberRole", d => MemberDesignEdits.Set(ids.Where(d.Members.ContainsKey).ToDictionary(id => id, id =>
            ((d.Members[id].Design ?? new MemberDesign()) with { Role = role }, d.Members[id].Placement ?? new SectionPlacement()))).Apply(d));

    internal static string Plain(string? s) => new string((s ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());

    private protected static void NodesExist(ModelDocument d, IReadOnlyList<int> ids)
    {
        if (ids is null || ids.Count == 0)
            throw new ProposalException("A operação precisa de pelo menos um nó.");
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
        if (d.Nodes.Values.FirstOrDefault(n => Math.Abs(n.X - X) < 1e-6 && Math.Abs(n.Y - Y) < 1e-6 && Math.Abs(n.Z - Z) < 1e-6) is { } same)
            throw new ProposalException($"Já existe o nó {same.Id} em ({F(X)}; {F(Y)}; {F(Z)}) m: use esse nó.");
        return [new($"nó novo ({d.NextNodeId})", "—", $"({F(X)}; {F(Y)}; {F(Z)}) m{LengthWarning(X, Y, Z)}")];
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
        // Nó levado até a outra ponta de uma barra (o topo do pilar descido ao chão) ou para cima de outro nó: a barra some
        // ou os dois nós ficam no mesmo ponto. Não é edição que se aprove sem saber.
        var target = new Vec3(X, Y, Z);
        if (d.Members.Values.FirstOrDefault(m => (m.Start.Id == No || m.End.Id == No)
                && DrawEdits.NodeAt(d, target) is { } at && (at.Id == m.Start.Id || at.Id == m.End.Id) && at.Id != No) is { } collapsed)
            throw new ProposalException($"A barra {collapsed.Id} ficaria com comprimento zero: o nó {No} iria para cima da outra ponta dela. Pergunte ao usuário o que ele quer (apagar a barra, outra posição).");
        if (DrawEdits.NodeAt(d, target) is { } other && other.Id != No)
            throw new ProposalException($"Já existe o nó {other.Id} em ({F(X)}; {F(Y)}; {F(Z)}) m: pergunte ao usuário se é para unir os dois nós ou usar outra posição.");
        // 3 m digitados como 300: a barra que chega no nó passa de 100 m e o aviso pergunta pelo cm
        var longest = d.Members.Values.Where(m => m.Start.Id == No || m.End.Id == No)
            .Select(m => m.Start.Id == No ? m.End : m.Start).Select(o => Math.Sqrt(Math.Pow(X - o.X, 2) + Math.Pow(Y - o.Y, 2) + Math.Pow(Z - o.Z, 2)))
            .DefaultIfEmpty(0).Max();
        return [new($"nó {No}", $"({F(n.X)}; {F(n.Y)}; {F(n.Z)}) m", $"({F(X)}; {F(Y)}; {F(Z)}) m{MemberLengthWarning(longest)}{LengthWarning(X, Y, Z)}")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => PropertyEdits.SetNodes([No], X, Y, Z);
}

/// <summary>
/// Troca a seção das barras: pela designação (uma já usada no modelo ou uma do catálogo) ou por uma seção composta,
/// montada pelo catálogo (<see cref="CompositeSpec"/>).
/// </summary>
public sealed record SetSectionOp(IReadOnlyList<int> Barras, string? Secao = null, CompositeSpec? Composta = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("A troca de seção precisa de pelo menos uma barra.");
        foreach (var id in Barras)
            if (!d.Members.ContainsKey(id))
                throw new ProposalException($"Não existe a barra {id}.");
        var name = ResolveSection(d, Secao, Composta).Name;
        var changes = Barras.Distinct().Select(id => new ProposalChange($"barra {id}, seção", d.Members[id].Section.Name, name)).ToList();
        // perfil de aço do catálogo numa barra de concreto (ou o contrário): a seção entra, mas o material fica errado
        var profile = ProfileCatalogs.FindAll(name).FirstOrDefault();
        var concreteSection = profile is not null && ConcreteSections.IsConcrete(profile.Shape);
        var mismatch = Barras.Distinct().Where(id => profile is not null && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(d.Members[id].Material) != concreteSection).ToList();
        if (mismatch.Count > 0)
            changes.Add(new("observação", "—", $"barra(s) {SteelCriterionOp.Ranges(mismatch)} de {d.Members[mismatch[0]].Material.Name} com seção {(concreteSection ? "de concreto" : "de aço")}: confira se é isso mesmo; o material muda pelo alterar_barras"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => ModelEdits.SetSection(Barras.Distinct().ToList(), ResolveSection(d, Secao, Composta));
}

/// <summary>
/// Seção composta pedida numa proposta (pedido do consolidador, 08/12/2026): perfil-base, disposição, ligação, dados
/// adicionais em mm e, se a disposição usar, o segundo perfil. Só dados de entrada: quem monta, valida e calcula as
/// propriedades é o catálogo (<see cref="CompositeSection"/>), com a mesma validação da tela.
/// Disposição e ligação aceitam o nome do código (<c>DoubleTee</c>, <c>Welded</c>) ou o rótulo do catálogo
/// ("Dupla em T", "soldada contínua"); os dados usam os nomes de <see cref="CompositeData"/> (<c>separation</c>...).
/// </summary>
public sealed record CompositeSpec(string Perfil, string Disposicao, string? Ligacao = null, CompositeData? Dados = null,
    string? SegundoPerfil = null)
{
    internal Section Build()
    {
        var profile = Profile(Perfil);
        var options = CompositeSection.OptionsFor(profile.Shape);
        var option = options.FirstOrDefault(o => Same(o.Arrangement.ToString(), Disposicao) || Same(o.Label, Disposicao))
            ?? throw new ProposalException($"A disposição \"{Disposicao}\" não serve para o perfil {profile.Designation}. " +
                $"Disponíveis: {string.Join("; ", options.Select(o => $"{o.Label} ({o.Arrangement})"))}.");
        var connection = Connection(option);
        var data = Dados ?? new CompositeData();

        // O catálogo ignora dado que a disposição não usa; numa proposta isso esconderia um erro, então recusa.
        var unused = typeof(CompositeData).GetProperties()
            .Where(p => !option.Data.Contains(p.Name) && !Equals(p.GetValue(data), p.GetValue(new CompositeData())))
            .Select(p => p.Name).ToList();
        if (unused.Count > 0)
            throw new ProposalException($"A disposição {option.Label} não usa {string.Join(", ", unused)}. " +
                $"Dados desta disposição (mm): {(option.Data.Count == 0 ? "nenhum" : string.Join(", ", option.Data))}.");

        try
        {
            // Com as quatro partes na referência ao catálogo, como a tela grava: sem elas a verificação não acha as cotas.
            return Catalog.CompositeReferences.ToSection(new CompositeSection(profile, option.Arrangement, connection, data,
                SegundoPerfil is null ? null : Profile(SegundoPerfil)));
        }
        catch (ArgumentException e)
        {
            throw new ProposalException($"Seção composta: {e.Message}");
        }
        catch (InvalidOperationException e)
        {
            throw new ProposalException($"Seção composta: {e.Message}");
        }
    }

    private CompositeConnection Connection(CompositeOption option)
    {
        if (string.IsNullOrWhiteSpace(Ligacao))
            return option.Connections.Count == 1
                ? option.Connections[0]
                : throw new ProposalException($"Informe a ligação de {option.Label}: {Labels(option)}.");
        return option.Connections.Cast<CompositeConnection?>().FirstOrDefault(c => Same(c!.Value.ToString(), Ligacao)
                || Same(CompositeSection.ConnectionLabel(c.Value), Ligacao) || Same(CompositeSection.ConnectionLabel(c.Value).Split(' ')[0], Ligacao))
            ?? throw new ProposalException($"A ligação \"{Ligacao}\" não serve para {option.Label}: use {Labels(option)}.");
    }

    private static string Labels(CompositeOption option) =>
        string.Join(", ", option.Connections.Select(c => $"{CompositeSection.ConnectionLabel(c)} ({c})"));

    private static CatalogProfile Profile(string? designation) =>
        ProfileCatalogs.FindAll(designation ?? "").FirstOrDefault()
        ?? throw new ProposalException($"Perfil \"{designation}\" não está no catálogo.");

    private static bool Same(string a, string? b) => ProposalOperation.Plain(a) == ProposalOperation.Plain(b);
}

/// <summary>Carga nodal (kN, kN·m, eixos globais) num caso existente, em cada nó.</summary>
public sealed record AddNodalLoadOp(string Caso, IReadOnlyList<int> Nos, double Fx = 0, double Fy = 0, double Fz = 0,
    double Mx = 0, double My = 0, double Mz = 0) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Case(d);
        NodesExist(d, Nos);
        Finite("Carga nodal", Fx, Fy, Fz, Mx, My, Mz);
        if (new[] { Fx, Fy, Fz, Mx, My, Mz }.All(v => v == 0))
            throw new ProposalException("Carga nodal com todos os valores nulos.");
        var value = $"F = ({F(Fx)}; {F(Fy)}; {F(Fz)}) kN, M = ({F(Mx)}; {F(My)}; {F(Mz)}) kN·m"
            + (new[] { Fx, Fy, Fz }.Any(v => Math.Abs(v) > 10_000) ? " (força acima de 10.000 kN: confira se não veio em N ou kgf)" : "")
            + (Fx == 0 && Fy == 0 ? UpwardWarning(c, Fz) : "");
        return Nos.Distinct().Select(id => new ProposalChange($"caso {c.Name}, nó {id}, carga nodal", "—", value)).ToList();
    }

    internal override EditCommand ToEdit(ModelDocument d) => LoadEdits.AddNodal(Case(d).Key, Nos.Distinct().ToList(), Fx, Fy, Fz, Mx, My, Mz);

    private LoadCaseEntry Case(ModelDocument d) =>
        d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, Caso, StringComparison.OrdinalIgnoreCase))
        ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\".");
}

/// <summary>
/// Barra nova entre dois pontos (m); usa os nós que já existem nos pontos e cria os que faltam. Opcionais: tipo de barra
/// (portico, trelica, contraventamento, escora), função (pilar, viga, diagonal, terca, tirante) e rotação do perfil em
/// graus em torno do eixo da barra. A seção vem pela designação (<c>secao</c>) ou composta (<c>composta</c>).
/// </summary>
public sealed record AddMemberOp(double Xi, double Yi, double Zi, double Xf, double Yf, double Zf, string? Secao, string Material,
    string? TipoBarra = null, string? Funcao = null, double? Rotacao = null, CompositeSpec? Composta = null, double? Torcao = null,
    string? Insercao = null, string? Face = null) : ProposalOperation
{
    /// <summary>
    /// Viga alinhada a uma face dos pilares das pontas (<c>face</c>: esquerda ou direita de quem vai do início ao fim, ou
    /// +x, -x, +y, -y na planta): o eixo desenhado desloca de meia largura do pilar menos meia largura da viga, como o
    /// engenheiro lança a viga de borda faceando o pilar. Só desenho; o cálculo segue pelo eixo dos nós.
    /// </summary>
    private (Vector3 Start, Vector3 End)? FaceOffsets(ModelDocument d, Section beam)
    {
        if (Face is null)
            return null;
        double dx = Xf - Xi, dy = Yf - Yi, dz = Zf - Zi, plan = Math.Sqrt(dx * dx + dy * dy);
        if (plan < 1e-9 || Math.Abs(dz) > 0.02 * plan)
            throw new ProposalException("Face só vale para viga horizontal: o pilar fica nas pontas e a viga corre ao lado dele.");
        var (nx, ny) = (Face.Trim().StartsWith('-') || Face.Trim().StartsWith('+') ? Face.Trim().ToLowerInvariant() : ProposalNames.Plain(Face)) switch
        {
            "esquerda" => (-dy / plan, dx / plan),
            "direita" => (dy / plan, -dx / plan),
            "+x" or "x" or "leste" => (1.0, 0.0),
            "-x" or "oeste" => (-1.0, 0.0),
            "+y" or "y" or "norte" => (0.0, 1.0),
            "-y" or "sul" => (0.0, -1.0),
            _ => throw new ProposalException($"Face \"{Face}\": use esquerda ou direita (de quem vai do início ao fim) ou +x, -x, +y, -y na planta."),
        };
        if (Math.Abs(nx * dx + ny * dy) > 1e-6 * plan)
            throw new ProposalException($"A face {Face} é paralela à viga: a face fica de um lado dela (esquerda/direita, ou o eixo perpendicular à viga).");
        if (beam.Bounds is not { } bb)
            throw new ProposalException($"A seção {beam.Name} não tem as medidas externas: sem elas não dá para alinhar a face.");
        var half = (bb.YMax - bb.YMin) / 2;
        var model = ModelBridge.ToModel(d);
        double? Column(double x, double y, double z)
        {
            var node = DrawEdits.NodeAt(d, new Vec3(x, y, z));
            if (node is null)
                return null;
            var column = model.Members.FirstOrDefault(m => (m.Start.Id == node.Id || m.End.Id == node.Id)
                && Math.Abs(m.End.Z - m.Start.Z) > 0.98 * m.Length && m.Section.Bounds is not null);
            if (column?.Section.Bounds is not { } cb)
                return null;
            var r = column.LocalAxes();
            // meia largura do pilar na direção da face: as projeções dos eixos locais y e z do pilar na normal da face
            return Math.Abs(r[1, 0] * nx + r[1, 1] * ny) * (cb.YMax - cb.YMin) / 2 + Math.Abs(r[2, 0] * nx + r[2, 1] * ny) * (cb.ZMax - cb.ZMin) / 2;
        }

        var (a, b) = (Column(Xi, Yi, Zi), Column(Xf, Yf, Zf));
        if (a is null && b is null)
            throw new ProposalException("Não há pilar com medidas nas pontas da viga: lance os pilares antes, ou pergunte ao usuário o deslocamento.");
        Vector3 At(double column) => new((float)(nx * (column - half)), (float)(ny * (column - half)), 0);
        if ((a ?? b)!.Value < half - 1e-6 || (b ?? a)!.Value < half - 1e-6)
            throw new ProposalException($"A viga ({Math.Round(2 * half * 100):0} cm) é mais larga que o pilar nessa direção: não há face para alinhar; pergunte ao usuário.");
        return (At(a ?? b!.Value), At(b ?? a!.Value));
    }

    /// <summary>Ponto de inserção pelo nome (<c>topo</c>: topo da seção na linha dos nós, como viga sob a laje); só desenho.</summary>
    private InsertionPoint? Point => Insercao switch
    {
        null => null,
        "topo" => InsertionPoint.TopCenter,
        "centro" => InsertionPoint.Centroid,
        "base" => InsertionPoint.BottomCenter,
        _ => throw new ProposalException($"Inserção \"{Insercao}\" desconhecida: use topo, centro ou base."),
    };

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Barra nova", Xi, Yi, Zi, Xf, Yf, Zf);
        Vec3 a = new(Xi, Yi, Zi), b = new(Xf, Yf, Zf);
        if ((a - b).Length <= DrawEdits.MergeTolerance)
            throw new ProposalException("Barra nova com as duas pontas no mesmo ponto.");
        if (DrawEdits.NodeAt(d, a) is { } na && DrawEdits.NodeAt(d, b) is { } nb && d.Members.Values.Any(m =>
                (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id)))
            throw new ProposalException($"Já existe barra entre {P(a)} e {P(b)}.");
        var section = ResolveSection(d, Secao, Composta);
        var material = ResolveMaterial(d, Material);
        var kind = Kind(TipoBarra) ?? MemberKind.Frame;
        var role = Role(Funcao) ?? MemberRole.Generic;
        var roll = Radians(Rotacao) ?? 0;
        if (Torcao is { } t && !(t > 0 && t <= 1))
            throw new ProposalException("O fator da rigidez à torção (torcao) vai de 0 (exclusive) a 1.");
        _ = Point;
        var face = FaceOffsets(d, section) is { } fo
            ? $", alinhada à face {Face} dos pilares (eixo desenhado a {F(Math.Round(Math.Sqrt(fo.Start.X * fo.Start.X + fo.Start.Y * fo.Start.Y), 3))} m do eixo dos pilares; só desenho, o cálculo fica pelo eixo)"
            : "";
        var extra = (role == MemberRole.Generic ? "" : $", {Name(role)}") + (roll == 0 ? "" : $", rotação {Degrees(roll)}")
            + (Torcao is { } f && f != 1 ? $", torção com {f.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR"))} da rigidez" : "");
        return [new($"barra nova {P(a)} → {P(b)} m", "—", $"{section.Name}, {Label(material)}, {Name(kind)}{extra}{face}{MemberLengthWarning((a - b).Length)}")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var add = DrawEdits.AddMember(new Vec3(Xi, Yi, Zi), new Vec3(Xf, Yf, Zf), ResolveSection(d, Secao, Composta), ResolveMaterial(d, Material),
            Kind(TipoBarra) ?? MemberKind.Frame, Role(Funcao) ?? MemberRole.Generic);
        var roll = Radians(Rotacao) ?? 0;
        var offsets = FaceOffsets(d, ResolveSection(d, Secao, Composta));
        // Liga a barra ao que ela toca, como o desenho na tela: as de pórtico se dividem nos nós e nos cruzamentos.
        return new EditCommand(add.NameKey, doc =>
        {
            var id = doc.NextMemberId;
            var next = add.Apply(doc);
            if (roll != 0)
                next = PropertyEdits.SetMembers([id], new MemberChanges { RollAngle = roll }).Apply(next);
            if (Torcao is { } t && t != 1 && next.Members.TryGetValue(id, out var added))
                next = next with { Members = next.Members.SetItem(id, added.WithModifiers((added.Modifiers ?? new StiffnessModifiers()) with { Torsion = t })) };
            if ((Point is { } point && point != InsertionPoint.Centroid || offsets is not null) && next.Members.TryGetValue(id, out var placed))
                next = MemberDesignEdits.Set(new Dictionary<int, (MemberDesign, SectionPlacement)>
                {
                    [id] = (placed.Design ?? new MemberDesign(), (placed.Placement ?? new SectionPlacement()) with
                    {
                        Point = Point ?? placed.Placement?.Point ?? InsertionPoint.Centroid,
                        GlobalOffsetAtStart = offsets?.Start ?? placed.Placement?.GlobalOffsetAtStart ?? Vector3.Zero,
                        GlobalOffsetAtEnd = offsets?.End ?? placed.Placement?.GlobalOffsetAtEnd ?? Vector3.Zero,
                    }),
                }).Apply(next);
            return next.Members.TryGetValue(id, out var m) ? DrawEdits.SplitAtNodes(DrawEdits.SplitAtCrossings(next, m), DrawEdits.MergeTolerance).Doc : next;
        });
    }
}

/// <summary>
/// Altera barras existentes pelo número: seção (designação ou composta), material, tipo de barra, função e rotação do
/// perfil (graus) e rótulas nas pontas (ambas, inicio, fim ou nenhuma: flexão solta, torção presa). Só os campos
/// informados mudam.
/// </summary>
public sealed record AlterMembersOp(IReadOnlyList<int> Barras, string? Secao = null, string? Material = null, string? TipoBarra = null,
    string? Funcao = null, double? Rotacao = null, CompositeSpec? Composta = null, string? Rotulas = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("A alteração precisa de pelo menos uma barra.");
        foreach (var id in Barras)
            if (!d.Members.ContainsKey(id))
                throw new ProposalException($"Não existe a barra {id}.");
        if (Secao is null && Composta is null && Material is null && TipoBarra is null && Funcao is null && Rotacao is null && Rotulas is null)
            throw new ProposalException("Diga o que alterar: secao (ou composta), material, tipoBarra, funcao, rotacao ou rotulas.");
        var ends = Ends(Rotulas);
        var section = Secao is null && Composta is null ? null : ResolveSection(d, Secao, Composta);
        var material = Material is null ? null : ResolveMaterial(d, Material);
        var kind = Kind(TipoBarra);
        var role = Role(Funcao);
        var roll = Radians(Rotacao);

        var changes = new List<ProposalChange>();
        foreach (var id in Barras.Distinct())
        {
            var m = d.Members[id];
            if (section is not null)
                changes.Add(new($"barra {id}, seção", m.Section.Name, section.Name));
            if (material is not null)
                changes.Add(new($"barra {id}, material", Label(m.Material), Label(material)));
            if (kind is not null)
                changes.Add(new($"barra {id}, tipo", Name(MemberKinds.KindOf(m)), Name(kind)));
            if (role is not null)
                changes.Add(new($"barra {id}, função", Name(m.Design?.Role ?? MemberRole.Generic), Name(role.Value)));
            if (roll is not null)
                changes.Add(new($"barra {id}, rotação do perfil", Degrees(m.RollAngle), Degrees(roll.Value)));
            if (ends is { } e)
                changes.Add(new($"barra {id}, pontas", Ends(m.ConnectionAtStart, m.ConnectionAtEnd), Ends(e.Start, e.End)));
        }

        return changes;
    }

    private static (EndConnection Start, EndConnection End)? Ends(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        null => null,
        "ambas" or "rotulada" or "rotuladas" => (EndConnection.Pinned, EndConnection.Pinned),
        "inicio" or "início" => (EndConnection.Pinned, EndConnection.Rigid),
        "fim" => (EndConnection.Rigid, EndConnection.Pinned),
        "nenhuma" or "rigida" or "rígida" or "engastada" => (EndConnection.Rigid, EndConnection.Rigid),
        _ => throw new ProposalException($"Rótulas \"{text}\": use ambas, inicio, fim ou nenhuma."),
    };

    private static string Ends(EndConnection start, EndConnection end) =>
        (start == EndConnection.Pinned, end == EndConnection.Pinned) switch
        {
            (true, true) => "rotuladas",
            (true, false) => "rótula no início",
            (false, true) => "rótula no fim",
            _ => start == EndConnection.Rigid && end == EndConnection.Rigid ? "rígidas" : "liberações próprias",
        };

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var ids = Barras.Distinct().ToList();
        var kind = Kind(TipoBarra);
        var (behavior, axial) = kind is { } k ? MemberKinds.Of(k) : default;
        var props = PropertyEdits.SetMembers(ids, new MemberChanges
        {
            Section = Secao is null && Composta is null ? null : ResolveSection(d, Secao, Composta),
            Material = Material is null ? null : ResolveMaterial(d, Material),
            RollAngle = Radians(Rotacao),
            Behavior = kind is null ? null : behavior,
            AxialLimit = kind is null ? null : axial,
            ConnectionAtStart = Ends(Rotulas)?.Start,
            ConnectionAtEnd = Ends(Rotulas)?.End,
        });
        var role = Role(Funcao);
        return role is null ? props : new EditCommand(props.NameKey, doc => SetRole(ids, role.Value).Apply(props.Apply(doc)));
    }
}

/// <summary>Apoio nos nós que estão nos pontos (m): <c>engaste</c>, <c>rotula</c> ou <c>livre</c> (tira o apoio).</summary>
public sealed record SetSupportOp(IReadOnlyList<double[]> Pontos, string Apoio) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var type = Type(Apoio);
        if (Pontos is null || Pontos.Count == 0)
            throw new ProposalException("O apoio precisa de pelo menos um ponto.");
        var nodes = Nodes(d);
        var changes = nodes.Select(n => new ProposalChange($"nó {n.Id}, apoio", Name(d, n.Id), Name(type))).ToList();
        // "tire os apoios": o que sobra sem apoio não calcula (mecanismo); a diferença diz, e quem aprova decide
        if (type == SupportType.None && d.Supports.Count > 0 && d.Supports.Keys.All(nodes.Select(n => n.Id).Contains))
            changes.Add(new("observação", "—", "o modelo fica sem nenhum apoio e não calcula (mecanismo): confira se é isso mesmo"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => DrawEdits.SetSupports(Nodes(d).Select(n => n.Id).ToList(), Type(Apoio));

    private List<Node> Nodes(ModelDocument d) => Pontos.Select(p =>
    {
        if (p is null || p.Length != 3)
            throw new ProposalException("Cada ponto precisa de três coordenadas.");
        Finite("Ponto do apoio", p);
        var v = new Vec3(p[0], p[1], p[2]);
        return DrawEdits.NodeAt(d, v) ?? throw new ProposalException($"Não há nó em {P(v)} m.");
    }).DistinctBy(n => n.Id).ToList();

    internal static SupportType Type(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "engaste" or "engastado" or "engastada" => SupportType.Fixed,
        "rotula" or "rótula" or "rotulado" or "rotulada" or "articulado" or "articulada" => SupportType.Pinned,
        "livre" => SupportType.None,
        _ => throw new ProposalException($"Tipo de apoio \"{name}\" desconhecido: use engaste, rotula ou livre."),
    };

    internal static string Name(SupportType t) => t switch
    {
        SupportType.Fixed => "engaste",
        SupportType.Pinned => "rótula",
        SupportType.None => "livre",
        _ => t.ToString(),
    };

    private static string Name(ModelDocument d, int node)
    {
        if (!d.Supports.TryGetValue(node, out var s))
            return "livre";
        var preset = SupportPresets.All.FirstOrDefault(p => p.Fixes.SequenceEqual(s.Fixes));
        return preset is null ? "personalizado" : Name(preset.Type);
    }
}

/// <summary>
/// Gerador de pórtico plano (ADR 0094): vãos e alturas dos pavimentos (m), pilares e vigas com as seções dadas e o
/// apoio na base. O plano é vertical, passa pela origem e corre ao longo de X ou de Y. Pilar e viga podem ter seção composta
/// (<c>compostaPilar</c>, <c>compostaViga</c>), no lugar da designação.
/// </summary>
public sealed record PlaneFrameOp(IReadOnlyList<double> Vaos, IReadOnlyList<double> Alturas, string? SecaoPilar, string? SecaoViga,
    string Material, string Apoio = "engaste", string Direcao = "X", double X = 0, double Y = 0, double Z = 0,
    CompositeSpec? CompostaPilar = null, CompositeSpec? CompostaViga = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Origem do pórtico", X, Y, Z);
        var lines = Lines();
        var column = ResolveSection(d, SecaoPilar, CompostaPilar).Name;
        var beam = ResolveSection(d, SecaoViga, CompostaViga).Name;
        var material = Label(ResolveMaterial(d, Material));
        var support = SetSupportOp.Name(SetSupportOp.Type(Apoio));
        var changes = DescribeFrame(lines, GeneratorEdits.PlaneFrameBase(lines), column, beam, material, support);
        return Vaos.Sum() > 1000 || Alturas.Sum() > 1000
            ? [.. changes, new ProposalChange("observação", "—", "vãos ou alturas somam mais de 1 km: confira se vieram em mm ou cm")]
            : changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) =>
        GeneratorEdits.PlaneFrame(new Vec3(X, Y, Z), Vaos, Alturas, AlongY(), ResolveSection(d, SecaoPilar, CompostaPilar), ResolveSection(d, SecaoViga, CompostaViga),
            ResolveMaterial(d, Material), SetSupportOp.Type(Apoio));

    private IReadOnlyList<GeneratorEdits.Line> Lines()
    {
        try
        {
            return GeneratorEdits.PlaneFrameLines(new Vec3(X, Y, Z), Vaos, Alturas, AlongY());
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }

    private bool AlongY() => AlongY(Direcao);
}

/// <summary>
/// Gerador de galpão de duas águas (roteiro 5.2b): pórticos transversais ao longo de X com o vão dado, um em cada ponta
/// dos módulos ao longo de Y; terças em cada divisão das águas e contraventamento em X (tirantes) na cobertura e nas
/// paredes laterais dos módulos das pontas. Só geometria, seções e apoios.
/// </summary>
/// <summary>Tesoura treliçada no lugar das vigas do galpão: altura no apoio (m), seção de montantes, diagonais e escoras (vazio = a do contraventamento) e desenho.</summary>
public sealed record TesouraGalpao(double Altura, string? SecaoDiagonal = null, string Modelo = "pratt");

public sealed record ShedOp(double Vao, IReadOnlyList<double> Modulos, double AlturaPilar, double AlturaCumeeira, int Tercas,
    string SecaoPilar, string SecaoViga, string SecaoTerca, string SecaoContraventamento, string Material, string Apoio = "engaste",
    double X = 0, double Y = 0, double Z = 0, PonteRolante? Ponte = null, int Naves = 1, Mezanino? Mezanino = null,
    TesouraGalpao? Tesoura = null, bool UmaAgua = false) : ProposalOperation
{
    private static readonly string[] Names = ["pilar novo", "viga nova", "terça nova", "tirante novo", "viga de rolamento nova", "pilar do mezanino novo", "viga do mezanino nova"];

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Origem do galpão", X, Y, Z);
        var lines = Lines();
        var sections = Sections(d).Select(s => s.Name).Append(Ponte is null ? "" : ResolveSection(d, Ponte.SecaoViga).Name)
            .Append(Mezanino?.SecaoPilar is { } mc ? ResolveSection(d, mc).Name : ResolveSection(d, SecaoPilar).Name)
            .Append(Mezanino is { } mz ? ResolveSection(d, mz.SecaoViga).Name : "").ToArray();
        var material = Label(ResolveMaterial(d, Material));
        var support = SetSupportOp.Name(SetSupportOp.Type(Apoio));
        return lines.Select(l => new ProposalChange($"{Names[Index(l)]} {P(l.Start)} → {P(l.End)} m", "—",
                $"{sections[Index(l)]}, {material}"))
            .Concat(GeneratorEdits.ShedBase(lines).Select(p => new ProposalChange($"base {P(p)} m, apoio", "—", support)))
            .Concat(Ponte is { } c ? [new ProposalChange("ponte rolante", "—", c.Describe())] : [])
            .Concat(Tesoura is { } t ? [TrussChange(d, t)] : [])
            .Concat(LongLines(lines.Select(l => (l.Start, l.End))))
            .ToList();
    }

    // As vigas viram o banzo de cima; o resto da tesoura (banzo de baixo, montantes, diagonais e escoras) sai do gerador da tela.
    private ProposalChange TrussChange(ModelDocument d, TesouraGalpao t)
    {
        var plain = (this with { Tesoura = null }).ToEdit(d).Apply(d).Members.Count;
        var added = ToEdit(d).Apply(d).Members.Count - plain;
        return new ProposalChange("tesoura treliçada em cada pórtico", "vigas de alma cheia",
            $"banzo de cima e de baixo em {ResolveSection(d, SecaoViga).Name}, montantes, diagonais e escoras em {ResolveSection(d, t.SecaoDiagonal ?? SecaoContraventamento).Name} " +
            $"({Plain(t.Modelo)}, altura no apoio {F(t.Altura)} m; {added} barras a mais)");
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var shed = Shed(d);
        if (Tesoura is not { } t)
            return shed;
        // Os mesmos limites da tela: a tesoura do gerador cobre até duas naves, sem mezanino e sem ponte rolante.
        if (Naves > 2 || Mezanino is not null || Ponte is not null)
            throw new ProposalException("A tesoura treliçada do gerador vale para galpão de uma ou duas naves, sem mezanino e sem ponte rolante.");
        var pattern = Plain(t.Modelo) switch
        {
            "pratt" => TrussPattern.Pratt,
            "howe" => TrussPattern.Howe,
            "warren" => TrussPattern.Warren,
            _ => throw new ProposalException($"Modelo da tesoura \"{t.Modelo}\": use pratt, howe ou warren."),
        };
        return Checked(() => GeneratorEdits.TrussRafters(shed, new Vec3(X, Y, Z), Vao, Modulos, Z + AlturaPilar, t.Altura, pattern,
            ResolveSection(d, SecaoViga), ResolveSection(d, t.SecaoDiagonal ?? SecaoContraventamento), ResolveMaterial(d, Material), Naves));
    }

    private EditCommand Shed(ModelDocument d)
    {
        var s = Sections(d);
        return Checked(() => GeneratorEdits.Shed(new Vec3(X, Y, Z), Vao, Modulos, AlturaPilar, AlturaCumeeira, Tercas, s[0], s[1], s[2], s[3],
            ResolveMaterial(d, Material), SetSupportOp.Type(Apoio), naves: Naves, mezzanineWidth: Mezanino?.Largura ?? 0, mezzanineHeight: Mezanino?.Altura ?? 0,
            mezzanineBeam: Mezanino is { } m ? ResolveSection(d, m.SecaoViga) : null, mezzanineColumn: Mezanino?.SecaoPilar is { } c ? ResolveSection(d, c) : null,
            crane: Ponte?.ToCrane(ResolveSection(d, Ponte.SecaoViga)), monoSlope: UmaAgua));
    }

    private Section[] Sections(ModelDocument d) =>
        [ResolveSection(d, SecaoPilar), ResolveSection(d, SecaoViga), ResolveSection(d, SecaoTerca), ResolveSection(d, SecaoContraventamento)];

    private static int Index(GeneratorEdits.ShedLine l) => l.Crane ? 4 : l.Mezzanine && l.Role != MemberRole.Tie ? (l.Role == MemberRole.Column ? 5 : 6) : Index(l.Role);

    private static int Index(MemberRole role) => role switch
    {
        MemberRole.Column => 0,
        MemberRole.Beam => 1,
        MemberRole.Purlin => 2,
        _ => 3,
    };

    private IReadOnlyList<GeneratorEdits.ShedLine> Lines()
    {
        try
        {
            return GeneratorEdits.ShedLines(new Vec3(X, Y, Z), Vao, Modulos, AlturaPilar, AlturaCumeeira, Tercas,
                naves: Naves, mezzanineWidth: Mezanino?.Largura ?? 0, mezzanineHeight: Mezanino?.Altura ?? 0,
                craneHeight: Ponte?.Altura ?? 0, craneOffset: Ponte?.Afastamento ?? 0.5, monoSlope: UmaAgua);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }
}

/// <summary>
/// Gerador de treliça plana (roteiro 5.2c): modelo Pratt, Howe ou Warren, vão em painéis iguais (número par), altura nos
/// apoios e no meio (iguais: banzos paralelos; a do meio maior: banzo curvo; a dos apoios nula: triangular). Barras
/// rotuladas, biapoiada (rótula fixa no início e móvel no fim). Banzo "reto" faz o superior em duas águas retas em vez da
/// parábola. Sem apoios (tesoura sobre pilares) a treliça se liga às barras de pórtico que passam pelos nós dela. Rígida
/// deixa todas as barras de pórtico (nós soldados).
/// </summary>
public sealed record TrussOp(string Modelo, double Vao, int Paineis, double AlturaApoio, double AlturaMeio, string SecaoBanzo,
    string SecaoDiagonal, string Material, string Direcao = "X", double X = 0, double Y = 0, double Z = 0, string Banzo = "curvo",
    bool Apoios = true, bool Rigida = false) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Origem da treliça", X, Y, Z);
        var lines = Lines();
        var chord = ResolveSection(d, SecaoBanzo).Name;
        var web = ResolveSection(d, SecaoDiagonal).Name;
        var material = Label(ResolveMaterial(d, Material));
        var (first, last) = GeneratorEdits.TrussSupports(Origin, Vao, AlongY(Direcao));
        var changes = lines.Select(l => new ProposalChange($"{(l.Role == MemberRole.Beam ? "banzo" : "diagonal ou montante")} novo {P(l.Start)} → {P(l.End)} m",
            "—", $"{(l.Role == MemberRole.Beam ? chord : web)}, {material}"));
        changes = changes.Concat(LongLines(lines.Select(l => (l.Start, l.End))));
        return Apoios
            ? changes.Append(new ProposalChange($"base {P(first)} m, apoio", "—", "rótula"))
                .Append(new ProposalChange($"base {P(last)} m, apoio", "—", "rótula móvel ao longo do vão")).ToList()
            : changes.ToList();
    }

    internal override EditCommand ToEdit(ModelDocument d) =>
        GeneratorEdits.Truss(Origin, Pattern(), Vao, Paineis, AlturaApoio, AlturaMeio, AlongY(Direcao), ResolveSection(d, SecaoBanzo),
            ResolveSection(d, SecaoDiagonal), ResolveMaterial(d, Material), StraightTop(), Apoios, Rigida);

    private bool StraightTop() => Plain(Banzo) switch
    {
        "curvo" or "parabola" => false,
        "reto" or "duas aguas" => true,
        _ => throw new ProposalException($"Banzo \"{Banzo}\" desconhecido: use curvo ou reto."),
    };

    private Vec3 Origin => new(X, Y, Z);

    private TrussPattern Pattern() => Modelo?.Trim().ToLowerInvariant() switch
    {
        "pratt" => TrussPattern.Pratt,
        "howe" => TrussPattern.Howe,
        "warren" => TrussPattern.Warren,
        _ => throw new ProposalException($"Modelo de treliça \"{Modelo}\" desconhecido: use pratt, howe ou warren."),
    };

    private IReadOnlyList<GeneratorEdits.TrussLine> Lines()
    {
        try
        {
            return GeneratorEdits.TrussLines(Origin, Pattern(), Vao, Paineis, AlturaApoio, AlturaMeio, AlongY(Direcao), StraightTop());
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }
}

/// <summary>
/// Gerador de pórtico espacial de vários andares (roteiro 5.2d): vãos ao longo de X e de Y e alturas dos pavimentos (m),
/// pilares em cada cruzamento de eixos, vigas nas duas direções em cada nível e o apoio na base.
/// </summary>
public sealed record SpaceFrameOp(IReadOnlyList<double> VaosX, IReadOnlyList<double> VaosY, IReadOnlyList<double> Alturas, string SecaoPilar,
    string SecaoViga, string Material, string Apoio = "engaste", double X = 0, double Y = 0, double Z = 0) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Origem do pórtico", X, Y, Z);
        var lines = Checked(() => GeneratorEdits.SpaceFrameLines(new Vec3(X, Y, Z), VaosX, VaosY, Alturas));
        return DescribeFrame(lines, GeneratorEdits.PlaneFrameBase(lines), ResolveSection(d, SecaoPilar).Name, ResolveSection(d, SecaoViga).Name,
            Label(ResolveMaterial(d, Material)), SetSupportOp.Name(SetSupportOp.Type(Apoio)));
    }

    internal override EditCommand ToEdit(ModelDocument d) =>
        GeneratorEdits.SpaceFrame(new Vec3(X, Y, Z), VaosX, VaosY, Alturas, ResolveSection(d, SecaoPilar), ResolveSection(d, SecaoViga),
            ResolveMaterial(d, Material), SetSupportOp.Type(Apoio));
}

/// <summary>
/// Gerador de grelha horizontal (roteiro 5.2d): vigas ao longo de X e de Y em cada eixo, com os vãos dados (m), no nível
/// da origem, e o apoio escolhido em todo o contorno.
/// </summary>
public sealed record GridOp(IReadOnlyList<double> VaosX, IReadOnlyList<double> VaosY, string SecaoViga, string Material, string Apoio = "rotula",
    double X = 0, double Y = 0, double Z = 0) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        Finite("Origem da grelha", X, Y, Z);
        var origin = new Vec3(X, Y, Z);
        var lines = Checked(() => GeneratorEdits.GridLines(origin, VaosX, VaosY));
        var beam = ResolveSection(d, SecaoViga).Name;
        return DescribeFrame(lines, GeneratorEdits.GridBoundary(origin, VaosX, VaosY), beam, beam, Label(ResolveMaterial(d, Material)),
            SetSupportOp.Name(SetSupportOp.Type(Apoio)));
    }

    internal override EditCommand ToEdit(ModelDocument d) =>
        GeneratorEdits.Grid(new Vec3(X, Y, Z), VaosX, VaosY, ResolveSection(d, SecaoViga), ResolveMaterial(d, Material), SetSupportOp.Type(Apoio));
}

/// <summary>
/// Casos de vento da NBR 6123 sobre os panos de carga (roteiro 5.1e): os dados do vento (V0, S1, categoria, classe, grupo
/// do S3, Cpi, direções, panos e, no formato 33, atrito C_f e excentricidade de 6.1.4) vão para o modelo, e o gerador da frente Vento calcula a pressão de cada pano em cada
/// caso. A IA leva só os dados; a pressão dinâmica, os coeficientes e as cargas saem do gerador.
/// </summary>
/// <param name="V0">Velocidade básica dada pelo usuário, m/s; zero para ler das isopletas em <paramref name="Latitude"/> e
/// <paramref name="Longitude"/> (graus WGS84, só na edição de 2023), e o valor lido aparece na diferença para o usuário conferir.</param>
public sealed record WindOp(double V0, IReadOnlyList<double> Cpi, double S1 = 1, string Categoria = "II", string? Classe = null,
    int GrupoS3 = 2, IReadOnlyList<double>? Direcoes = null, IReadOnlyList<int>? Panos = null, string Edicao = "NBR6123:2023",
    double? Atrito = null, bool Excentricidade = false, double? Latitude = null, double? Longitude = null)
    : ProposalOperation
{
    /// <summary>V0 do usuário ou, sem ele, o das isopletas da Figura 1 no local; erro se não houver nenhum dos dois.</summary>
    private (double V0, string? From) BasicSpeed()
    {
        if (V0 > 0)
            return (V0, null);
        if (Latitude is not { } lat || Longitude is not { } lon)
            throw new ProposalException("Vento: informe V0 ou a latitude e a longitude do local para ler as isopletas.");
        var edition = EditionName(Edicao).Split(':').Last();
        double? v;
        try
        {
            v = (edition == "1988" ? Reacao.Codes.Nbr.Nbr6123.Edition1988 : Reacao.Codes.Nbr.Nbr6123.Edition2023).BasicSpeedAt(lon, lat);
        }
        catch (NotSupportedException e)
        {
            throw new ProposalException(e.Message + " Informe V0.");
        }

        return v is { } found
            ? (found, $"isopletas da Figura 1 ({Edicao}) em latitude {F(lat)}°, longitude {F(lon)}°")
            : throw new ProposalException($"Latitude {F(lat)}°, longitude {F(lon)}° fica fora do mapa de isopletas: informe V0.");
    }

    /// <summary>
    /// Edição da NBR 6123 que o Reação tem: "2023", "NBR 6123:2023" e "NBR6123:2023" dão a de 2023; idem 1988. Outra norma
    /// (Eurocódigo, ASCE) é recusada: o gerador só calcula pela NBR 6123, e gravar outro nome enganaria o memorial.
    /// </summary>
    private static string EditionName(string? text)
    {
        var plain = ProposalNames.Plain(text ?? "").Replace(":", "").Replace(".", "").Replace("abnt", "");
        return plain switch
        {
            "" or "2023" or "nbr61232023" => "NBR6123:2023",
            "1988" or "nbr61231988" => "NBR6123:1988",
            _ => throw new ProposalException($"Edição \"{text}\": o vento do Reação é só pela NBR 6123 (NBR6123:2023, a padrão, ou NBR6123:1988). " +
                "Diga ao usuário que outra norma não existe no programa."),
        };
    }

    /// <summary>"III", "iii", "3", "Cat. III" ou "categoria 3" dão "III".</summary>
    private static string CategoryName(string? text)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(text?.Trim().ToUpperInvariant() ?? "", @"^(CATEGORIA|CAT\.?)\s*", "");
        return t switch { "1" => "I", "2" => "II", "3" => "III", "4" => "IV", "5" => "V", _ => t };
    }

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        // Acima do mapa (50 m/s) e na faixa de 30 a 50 m/s em km/h (108 a 180) o mais comum é o V0 ter vindo em km/h.
        if (V0 is > 50 and <= 180 && V0 / 3.6 is >= 30 and <= 50)
            throw new ProposalException($"V0 {F(V0)} m/s passa do mapa de isopletas (30 a 50 m/s): se veio em km/h, {F(V0)} km/h = {F(Math.Round(V0 / 3.6, 1))} m/s. " +
                "Escreva em m/s e mostre a conversão na justificativa.");
        var settings = Settings(d);
        if (settings.Validate() is { Count: > 0 } errors)
            throw new ProposalException(string.Join(" ", errors));
        if (OnlySettings(d))
        {
            // Torre, árvore, treliça solta: sem pano, o vento vai às barras (vento_barras) ou ao dinâmico; aqui só os dados.
            // sem gerador para conferir, o V0 passa aqui pela faixa do mapa de isopletas da edição escolhida
            try
            {
                (settings.Edition == "NBR6123:1988" ? Reacao.Codes.Nbr.Nbr6123.Edition1988 : Reacao.Codes.Nbr.Nbr6123.Edition2023).CharacteristicSpeed(settings.V0, 1, 1, 1);
            }
            catch (ArgumentOutOfRangeException e)
            {
                throw new ProposalException(e.Message.Split(" (Parameter")[0]);
            }

            List<ProposalChange> only = [new("dados do vento", d.Wind is { } was ? Summary(was) : "—", Summary(settings)),
                new("observação", "—", "sem panos de carga: só os dados do vento, para vento_barras e vento_dinamico; nenhum caso nos panos")];
            if (BasicSpeed().From is { } source)
                only.Insert(0, new ProposalChange("V0 lido do mapa", "—", $"{F(settings.V0)} m/s pelas {source}; confira com o usuário"));
            return only;
        }

        if (Cpi is null || Cpi.Count == 0)
            throw new ProposalException("Vento: informe ao menos um Cpi.");
        WindGeneration g;
        try
        {
            g = Generate(d, settings);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            throw new ProposalException(e.Message);
        }

        var changes = new List<ProposalChange>
        {
            new("dados do vento", d.Wind is { } old ? Summary(old) : "—", Summary(settings)),
        };
        if (BasicSpeed().From is { } from)
            changes.Insert(0, new ProposalChange("V0 lido do mapa", "—", $"{F(settings.V0)} m/s pelas {from}; confira com o usuário"));
        changes.AddRange(g.Warnings.Select(w => new ProposalChange("observação do gerador", "—", w)));
        foreach (var w in g.Cases)
        {
            var existing = d.LoadCases.FirstOrDefault(c => c.WindOrigin is not null && c.WindOrigin == w.Case.WindOrigin);
            changes.AddRange(w.Case.PanelLoads.Select(l => new ProposalChange($"caso {w.Case.Name}, pano P{l.Panel}",
                existing?.Loads.OfType<PanelLoad>().FirstOrDefault(o => o.Panel == l.Panel) is { } before ? $"{F(before.Value)} kN/m²" : "—",
                $"{F(l.Value)} kN/m² na normal do pano")));
        }

        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var settings = Settings(d);
        return WindEdits.ApplyGenerated(settings, OnlySettings(d) ? [] : Generate(d, settings).Cases.Select(c => c.Case).ToList());
    }

    private bool OnlySettings(ModelDocument d) => d.LoadPanels.IsEmpty || Panos is { Count: 0 };

    private static WindGeneration Generate(ModelDocument d, WindSettings settings) =>
        WindCaseGenerator.Generate(ModelBridge.ToModel(d with { Wind = settings }));

    private WindSettings Settings(ModelDocument d) => new()
    {
        Edition = EditionName(Edicao),
        V0 = BasicSpeed().V0,
        S1 = S1,
        Category = CategoryName(Categoria),
        BuildingClass = string.IsNullOrWhiteSpace(Classe) ? null : Classe.Trim().ToUpperInvariant(),
        S3Group = GrupoS3,
        Cpi = Cpi is { Count: > 0 } ? Cpi : OnlySettings(d) ? [0] : [],
        Directions = Direcoes is { } dirs && dirs.FirstOrDefault(x => Math.Abs(x / 90 - Math.Round(x / 90)) > 1e-9) is var odd && dirs.Any(x => Math.Abs(x / 90 - Math.Round(x / 90)) > 1e-9)
            ? throw new ProposalException($"Direção do vento {F(odd)}°: a NBR 6123 dá os coeficientes das edificações só a 0° e 90° (use múltiplos de 90). Diga isso ao usuário; para torre ou barras inclinadas, vento_barras aceita outros ângulos.")
            : Direcoes ?? [0, 90, 180, 270],
        Panels = Panos is { Count: 0 } ? null : Panos,
        Friction = Atrito,
        Eccentric = Excentricidade,
    };

    private static string Summary(WindSettings w) =>
        $"{w.Edition}, V0 = {F(w.V0)} m/s, S1 = {F(w.S1)}, categoria {w.Category}, classe {w.BuildingClass ?? "automática"}, " +
        $"S3 grupo {w.S3Group}, Cpi {string.Join(" e ", w.Cpi.Select(F))}, direções {string.Join(", ", w.Directions.Select(F))}°, " +
        $"panos {(w.Panels is null ? "todos" : string.Join(", ", w.Panels))}, atrito {(w.Friction is { } cf ? F(cf) : "padrão")}" +
        (w.Eccentric ? ", com excentricidade (6.1.4)" : "");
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

    /// <summary>
    /// Rótulos de cada operação (mesma ordem), como pavimento e tipo, para a tela marcar de uma vez tudo o que tem o mesmo
    /// rótulo; vazio quando quem propôs não rotulou (a tela agrupa pelo tipo da operação).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Tags { get; private init; } = [];

    /// <summary>O modelo como ficaria com todas as operações, sobre o documento de quando a proposta chegou. Não entra no histórico.</summary>
    public ModelDocument Preview { get; private init; } = null!;

    /// <summary>O documento de quando a proposta chegou: o "antes" da comparação com <see cref="Preview"/>.</summary>
    public ModelDocument Base { get; private init; } = null!;

    public ProposalStatus Status { get; internal set; } = ProposalStatus.Pendente;

    /// <summary>Índices das operações aplicadas.</summary>
    public IReadOnlyList<int> Applied { get; internal set; } = [];

    private static readonly IReadOnlyDictionary<Type, string> Names = typeof(ProposalOperation)
        .GetCustomAttributes(typeof(JsonDerivedTypeAttribute), false).Cast<JsonDerivedTypeAttribute>()
        .ToDictionary(a => a.DerivedType, a => (string)a.TypeDiscriminator!);

    private static string Name(ProposalOperation op) => Names.GetValueOrDefault(op.GetType(), op.GetType().Name);

    /// <summary>
    /// Onde o usuário faz à mão o que a operação faz, como os botões da faixa de opções em português (aba > botão). Toda
    /// recusa aponta para ela: quando o assistente não consegue, o usuário sabe para onde ir.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Screens = new Dictionary<string, string>
    {
        ["acrescentar_no"] = "Modelo > Nó",
        ["mover_no"] = "Modelo > Mover",
        ["trocar_secao"] = "Modelo > Selecionar, e a seção no painel de propriedades da barra",
        ["alterar_barras"] = "Modelo > Selecionar, e o painel de propriedades da barra",
        ["acrescentar_barra"] = "Modelo > Barra",
        ["remover"] = "Modelo > Selecionar, e Excluir (tecla Delete)",
        ["definir_apoio"] = "Modelo > Apoio",
        ["gerar_portico"] = "Modelo > Geradores",
        ["gerar_galpao"] = "Modelo > Geradores",
        ["gerar_trelica"] = "Modelo > Geradores",
        ["gerar_portico_espacial"] = "Modelo > Geradores",
        ["gerar_predio_aco"] = "Modelo > Geradores",
        ["gerar_grelha"] = "Modelo > Geradores",
        ["gerar_torre"] = "Modelo > Geradores",
        ["copia_polar"] = "Modelo > Matriz",
        ["agrupar_barras"] = "Modelo > Agrupar",
        ["unir_peca"] = "Modelo > Unir em peça",
        ["acrescentar_placa"] = "Modelo > Laje (ou Parede)",
        ["tipo_laje"] = "Modelo > Selecionar a laje, e o tipo no painel de propriedades",
        ["armadura_laje"] = "Resultados > Concreto NBR 6118, aba das lajes",
        ["cabo_laje"] = "Modelo > Selecionar a laje, e os cabos no painel de propriedades",
        ["abertura"] = "Modelo > Abertura",
        ["acrescentar_pano"] = "Modelo > Pano",
        ["diafragma"] = "Modelo > Pavimentos",
        ["perfil"] = "Configuração > Biblioteca (perfis do usuário)",
        ["criterio_aco"] = "Modelo > Selecionar, e o Tipo de barra no painel de propriedades",
        ["criterio_madeira"] = "Modelo > Selecionar, e o Tipo de barra no painel de propriedades",
        ["criterio_concreto"] = "Configuração > Concreto (Configurações do concreto)",
        ["viga_mista"] = "Modelo > Selecionar, e o Tipo de barra no painel de propriedades",
        ["acrescentar_caso"] = "Cargas > Casos de carga",
        ["cor_caso"] = "Cargas > Casos de carga",
        ["acrescentar_carga_nodal"] = "Cargas > Nodal",
        ["acrescentar_carga_barra"] = "Cargas > Na barra",
        ["carga_laje"] = "Cargas > Superfície",
        ["carga_pano"] = "Cargas > Superfície",
        ["carga_biblioteca"] = "Cargas > Biblioteca",
        ["gerar_combinacoes"] = "Cargas > Combinações",
        ["acrescentar_combinacao"] = "Cargas > Combinações",
        ["gerar_vento"] = "Cargas > Vento NBR 6123",
        ["vento_barras"] = "Cargas > Vento NBR 6123, aba das barras",
        ["vento_dinamico"] = "Cargas > Vento dinâmico",
        ["acrescentar_caso_sismico"] = "Cargas > Sismo NBR 15421",
        ["definir_imperfeicao"] = "Análise > γz (imperfeição geométrica)",
        ["acrescentar_ligacao"] = "Análise > Ligações",
        ["gerar_ligacoes"] = "Análise > Ligações",
        ["ligacoes_projeto"] = "Análise > Ligações (Ligações do projeto)",
        ["gerar_passarela"] = "Modelo > Geradores",
        ["segunda_ordem"] = "Análise > Critérios do cálculo (P-Delta)",
        ["dimensionar_sapatas"] = "Análise > Fundações (Otimizar as sapatas)",
        ["vibracao_piso"] = "Modelo > Tipo de barra (vibração do piso)",
        ["mascara"] = "Arquivo > Máscara",
        ["modelo_ligacao"] = "Análise > Ligações",
        ["fundacao"] = "Análise > Fundações",
        ["armadura"] = "Resultados > Detalhar concreto",
        ["dimensionar_aco"] = "Resultados > Mais leve por grupo",
        ["cargas_parede"] = "Arquivo > Máscara (Propor carga das paredes)",
        ["escada"] = "Resultados > Concreto NBR 6118, aba Escadas",
        ["remover_escada"] = "Resultados > Concreto NBR 6118, aba Escadas",
        ["choque_veiculo"] = "Cargas > Choque de veículo",
        ["empuxo_parede"] = "Cargas > Empuxo em parede",
        ["pisos_reducao"] = "Resultados > Redução NBR 6120",
        ["importar_csv"] = "Arquivo > Importar CSV",
    };

    /// <summary>A tela da operação (pelo "tipo"), ou nula se não houver.</summary>
    public static string? ScreenFor(string? tipo) => tipo is not null && Screens.TryGetValue(tipo, out var s) ? s : null;

    /// <summary>Fim de toda recusa: nada mudou e onde o usuário faz à mão.</summary>
    public static string Unchanged(string? tipo) => " Nada mudou no modelo" + (ScreenFor(tipo) is { } s ? $"; na tela: {s}." : ".");

    /// <summary>Valida as operações contra o documento e monta a proposta. Inválida lança <see cref="ProposalException"/>.</summary>
    public static Proposal Create(ModelDocument document, string client, string justification, IReadOnlyList<ProposalOperation> operations,
        IReadOnlyList<IReadOnlyList<string>>? tags = null)
    {
        if (operations is null || operations.Count == 0)
            throw new ProposalException("A proposta não tem operações.");
        if (operations.Any(o => o is null))
            throw new ProposalException("Operação vazia na proposta.");
        if (tags is not null && tags.Count != operations.Count)
            throw new ArgumentException("Um rótulo por operação.", nameof(tags));

        // Valida em sequência, como será aplicada: uma operação pode usar o nó criado pela anterior.
        var changes = new List<IReadOnlyList<ProposalChange>>();
        var resolved = new List<ProposalOperation>();
        var d = document;
        for (var i = 0; i < operations.Count; i++)
        {
            try
            {
                var (op, picked) = Select(operations[i], d);
                resolved.Add(op);
                changes.Add([.. picked, .. op.Describe(d)]);
                d = op.ToEdit(d).Apply(d);
            }
            catch (ProposalException e)
            {
                throw new ProposalException($"Operação {i + 1} ({Name(operations[i])}): {e.Message}{Unchanged(Name(operations[i]))}");
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException
                                           or IndexOutOfRangeException or NotSupportedException)
            {
                // O que o núcleo recusa (valor fora do domínio, objeto que não existe) chega ao assistente como recusa, não como falha.
                throw new ProposalException($"Operação {i + 1} ({Name(operations[i])}) recusada: {e.Message.Split(" (Parameter")[0]}{Unchanged(Name(operations[i]))}");
            }
        }

        return new Proposal(Guid.NewGuid().ToString("N")[..12], string.IsNullOrWhiteSpace(client) ? "assistente" : client.Trim(),
            justification?.Trim() ?? "", resolved, changes) { Preview = d, Base = document, Tags = tags ?? [] };
    }

    /// <summary>Alvo da linha da diferença que mostra o filtro de barras e a contagem.</summary>
    public const string SelectionTarget = "seleção de barras";

    /// <summary>
    /// Troca cada filtro de barras da operação (<see cref="MemberSelection"/> ainda vazia) pelos números do documento, como
    /// está neste passo da proposta, e devolve a linha da diferença com o filtro e a contagem.
    /// </summary>
    private static (ProposalOperation Op, List<ProposalChange> Lines) Select(ProposalOperation op, ModelDocument d)
    {
        var lines = new List<ProposalChange>();
        foreach (var p in op.GetType().GetProperties().Where(p => p.PropertyType == typeof(IReadOnlyList<int>) && p.CanWrite))
        {
            if (p.GetValue(op) is not MemberSelection { Resolved: false } pending)
                continue;
            var ids = pending.Filter.Resolve(d);
            op = (ProposalOperation)op.GetType().GetMethod("<Clone>$")!.Invoke(op, null)!;
            p.SetValue(op, new MemberSelection(pending.Filter, ids));
            lines.Add(new(SelectionTarget, pending.Filter.Describe(), $"{ids.Count} barra(s): {SteelCriterionOp.Ranges(ids)}"));
        }

        return (op, lines);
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
                if (!Operations[i].Describe(d).SequenceEqual(Changes[i].Where(c => c.Alvo != SelectionTarget)))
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

/// <summary>
/// Remove barras e lajes (com as cargas delas; os nós ficam). Serve a quem lançou e agora tira, como a revisão da
/// arquitetura que apagou uma parede; o usuário aprova item a item como qualquer proposta.
/// </summary>
public sealed record RemoveOp(IReadOnlyList<int>? Barras = null, IReadOnlyList<int>? Lajes = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (members, plates) = (Barras ?? [], Lajes ?? []);
        if (members.Count + plates.Count == 0)
            throw new ProposalException("A remoção precisa de pelo menos uma barra ou laje.");
        if (members.FirstOrDefault(id => !d.Members.ContainsKey(id)) is var m and not 0)
            throw new ProposalException($"Não existe a barra {m}.");
        if (plates.FirstOrDefault(id => !d.Plates.ContainsKey(id)) is var p and not 0)
            throw new ProposalException($"Não existe a laje {p}.");
        return [.. members.Distinct().Select(id => new ProposalChange($"barra {id}", d.Members[id].Section.Name, "removida")),
            .. plates.Distinct().Select(id => new ProposalChange($"laje {id}", F(d.Plates[id].Thickness) + " m", "removida")),
            .. Consequences(d, members.ToHashSet())];
    }

    /// <summary>
    /// O que a remoção deixa para trás, para quem aprova ver: o modelo sem barras, ou barras que perdem o caminho até um
    /// apoio (o cálculo acusaria mecanismo). Só aviso: a remoção pedida pelo usuário continua valendo.
    /// </summary>
    private static IEnumerable<ProposalChange> Consequences(ModelDocument d, HashSet<int> gone)
    {
        if (gone.Count == 0)
            yield break;
        var left = d.Members.Values.Where(m => !gone.Contains(m.Id)).ToList();
        if (left.Count == 0)
        {
            yield return new ProposalChange("observação", "—", "o modelo fica sem barras: confirme com o usuário que é para apagar tudo");
            yield break;
        }

        // Nós ligados a um apoio pelas barras que ficam (as lajes também ligam os nós delas).
        var reached = new HashSet<int>(d.Supports.Keys);
        // shortcut: a laje liga só os nós nos cantos do contorno; nó no meio da borda conta pelas barras.
        int[] Corners(Plate p) => [.. p.Outline.Select(v => DrawEdits.NodeAt(d, new Vec3(v.X, v.Y, v.Z))?.Id ?? 0).Where(id => id != 0)];
        var links = left.Select(m => new[] { m.Start.Id, m.End.Id }).Concat(d.Plates.Values.Select(Corners)).ToList();
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var l in links.Where(l => l.Any(reached.Contains) && !l.All(reached.Contains)))
                grew |= l.Aggregate(false, (any, n) => reached.Add(n) | any);
        }

        var loose = left.Where(m => !reached.Contains(m.Start.Id) && !reached.Contains(m.End.Id)).Select(m => m.Id).Order().ToList();
        if (loose.Count > 0)
            yield return new ProposalChange("observação", "—",
                $"barras {SteelCriterionOp.Ranges(loose)} ficam sem caminho até um apoio: o cálculo acusa mecanismo; confirme com o usuário ou apague-as também");
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (members, plates) = (ModelEdits.DeleteMembers([.. (Barras ?? []).Distinct()]), PlateEdits.DeletePlates([.. (Lajes ?? []).Distinct()]));
        return new EditCommand("edit.deleteMembers", x => plates.Apply(members.Apply(x)), (Barras?.Count ?? 0) + (Lajes?.Count ?? 0));
    }
}
