using System.Collections.Immutable;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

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
    bool? SemFlambagem = null, string? Mesa = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var designs = Designs(d);
        // L_b ou comprimento de flambagem acima de 2 vezes a barra mais longa (o balanço usa 2L) é quase sempre cm.
        var longest = Barras.Where(d.Members.ContainsKey).Select(id => d.Members[id]).Select(m => Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2) + Math.Pow(m.End.Z - m.Start.Z, 2))).DefaultIfEmpty(0).Max();
        string Long(double v) => longest > 0 && v > 2 * longest + 1e-9 ? $" (mais de 2 vezes a barra de {F(Math.Round(longest, 3))} m: confira se não veio em cm)" : "";
        var parts = new List<string>();
        if (FlambagemY is { } ly) parts.Add($"flambagem em y {F(ly)} m{Long(ly)}");
        if (Ky is { } ky) parts.Add($"K em y {F(ky)}");
        if (FlambagemZ is { } lz) parts.Add($"flambagem em z {F(lz)} m{Long(lz)}");
        if (Kz is { } kz) parts.Add($"K em z {F(kz)}");
        if (Lb is { } lb) parts.Add($"L_b {F(lb)} m{Long(lb)}");
        if (Travamentos is { Count: > 0 } t) parts.Add($"travamentos em {string.Join("; ", t.Select(F))} m");
        if (Mesa is not null && (Lb is not null || Travamentos is not null)) parts.Add($"na mesa {Flanges()}");
        if (Flecha is { } f) parts.Add($"flecha L/{F(f)}");
        if (PreTensionado is { } pt) parts.Add(pt ? "pré-tensionado (sem limite de esbeltez)" : "sem pré-tensão");
        if (SemFlambagem is { } sf) parts.Add(sf ? "sem verificar flambagem" : "verifica flambagem");
        List<ProposalChange> changes = [new($"barras {Ranges(designs.Keys)}", "critério atual", string.Join(", ", parts))];
        if (Softer(d) is { Count: > 0 } softer)
            changes.Add(new("critério mais brando", "—", string.Join("; ", softer) +
                ": a verificação fica menos exigente; só com pedido do usuário, nunca para fazer a barra passar"));
        return changes;
    }

    /// <summary>
    /// O que a proposta afrouxa em relação ao critério de agora: flambagem desligada, pré-tensão (sem limite de
    /// esbeltez), flecha mais folgada, K, comprimento de flambagem ou L_b menores. A diferença mostra, para quem aprova ver.
    /// </summary>
    private List<string> Softer(ModelDocument d)
    {
        var list = new List<string>();
        foreach (var id in Barras.Distinct().Where(d.Members.ContainsKey))
        {
            var m = d.Members[id];
            var x = CriterionEdits.Effective(d, m);
            var length = Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2) + Math.Pow(m.End.Z - m.Start.Z, 2));
            double Kl(BucklingAxis? a) => a?.Length ?? (a?.Factor ?? 1) * length;
            if (SemFlambagem == true && !x.SkipBuckling) list.Add("deixa de verificar a flambagem");
            if (PreTensionado == true && !x.Pretensioned) list.Add("tira o limite de esbeltez (pré-tensionado)");
            if (Flecha is { } f && x.Deflection?.Total?.Ratio is { } n && f < n) list.Add($"flecha L/{F(f)}, mais folgada que a de agora, L/{F(n)}");
            // Sem limite de agora: compara com o mais folgado do Anexo C da NBR 8800 para vigas (L/180, terças de cobertura).
            if (Flecha is { } g && x.Deflection?.Total?.Ratio is null && g < 180) list.Add($"flecha L/{F(g)}, mais folgada que os limites do Anexo C da NBR 8800 (L/180 a L/350 nas vigas)");
            if ((Ky is { } ky ? ky * length : FlambagemY) is { } ly && ly < Kl(x.BucklingY) - 1e-9) list.Add("comprimento de flambagem em y menor que o de agora");
            if ((Kz is { } kz ? kz * length : FlambagemZ) is { } lz && lz < Kl(x.BucklingZ) - 1e-9) list.Add("comprimento de flambagem em z menor que o de agora");
            var lbNow = x.LateralBuckling?.Top?.UnbracedLength ?? length;
            if (Lb is { } lb && lb < lbNow - 1e-9) list.Add($"L_b {F(lb)} m, menor que o de agora ({F(Math.Round(lbNow, 3))} m): confirme que o travamento existe");
            // Travamentos dão o L_b pelo maior trecho entre eles (com as pontas da barra).
            if (Travamentos is { Count: > 0 } t && t.Where(p => p > 0 && p < length).Append(0).Append(length).Order().ToList() is var stops
                && stops.Zip(stops.Skip(1), (a, b) => b - a).Max() is var gap && gap < lbNow - 1e-9)
                list.Add($"travamentos deixam L_b de {F(Math.Round(gap, 3))} m, menor que o de agora ({F(Math.Round(lbNow, 3))} m): confirme que o travamento existe");
        }

        return [.. list.Distinct()];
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
        if (Mesa is not null && Lb is null && Travamentos is null)
            throw new ProposalException("Mesa diz qual mesa o L_b ou os travamentos seguram: informe um deles.");
        Flanges();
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
                LateralBuckling = flange is null ? x.LateralBuckling : Flanges() switch
                {
                    // A laje trava só a mesa em contato com ela (NBR 8800 5.4.2): a outra fica como estava.
                    "superior" => (x.LateralBuckling ?? new LateralBuckling()) with { Top = flange },
                    "inferior" => (x.LateralBuckling ?? new LateralBuckling()) with { Bottom = flange },
                    _ => (x.LateralBuckling ?? new LateralBuckling()) with { Top = flange, Bottom = flange },
                },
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

    private string Flanges() => ProposalNames.Plain(Mesa ?? "") switch
    {
        "" or "ambas" or "asduas" => "ambas",
        "superior" or "decima" or "topo" => "superior",
        "inferior" or "debaixo" or "base" => "inferior",
        _ => throw new ProposalException($"Mesa \"{Mesa}\": use ambas, superior ou inferior."),
    };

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
            $"{string.Join(" + ", terms.Select(t => $"{F(t.Factor)}·{d.LoadCases.First(c => c.Key == t.CaseKey).Name}"))} (estado {kind})"
            // ação favorável na NBR 8681 entra com γ = 1,0 (ou 0), não com fator negativo: o sinal inverte a carga
            + (terms.Any(t => t.Factor < 0) ? "; fator negativo inverte a carga do caso (a ação favorável da NBR 8681 entra com 1,0 ou fica fora): confira se é isso mesmo" : "")),
            .. Weak(d, terms, kind == "último")];
    }

    /// <summary>
    /// Combinação última mais branda que a NBR 8681 permite: nenhuma ação variável com o γ dela (a principal entra com
    /// pelo menos 1,2 na combinação especial e 1,4 na normal), ou ação permanente entre 0 e 1,0. Só aviso: a combinação é do
    /// usuário (a do memorial que ele trouxe).
    /// </summary>
    private static IEnumerable<ProposalChange> Weak(ModelDocument d, ImmutableArray<CombinationTerm> terms, bool ultimate)
    {
        if (!ultimate)
            yield break;
        var nature = terms.ToDictionary(t => t.CaseKey, t => d.LoadCases.First(c => c.Key == t.CaseKey).Nature);
        var variable = terms.Where(t => nature[t.CaseKey] is LoadNature.Variable or LoadNature.Wind or LoadNature.Temperature).ToList();
        // excepcional e sismo entram com 1,0 (combinação excepcional): não contam
        if (terms.Any(t => nature[t.CaseKey] is LoadNature.Exceptional or LoadNature.Seismic))
            variable.Clear();
        // só ações permanentes, todas com fator até 1,0: é a combinação da ação favorável, sem nenhuma desfavorável
        if (variable.Count == 0 && terms.All(t => nature[t.CaseKey] is LoadNature.Permanent) && terms.Max(t => t.Factor) <= 1.0)
            yield return new ProposalChange("observação", "—",
                "combinação última só com ações permanentes a 1,0 ou menos: a NBR 8681 usa 1,0 só para a ação favorável; a combinação fica abaixo da norma; confirme com o usuário");
        if (variable.Count > 0 && variable.Max(t => t.Factor) < 1.2)
            yield return new ProposalChange("observação", "—",
                $"nenhuma ação variável com γ da NBR 8681 (a principal entra com 1,4, ou 1,2 na combinação especial): a combinação última fica abaixo da norma; confirme com o usuário");
        if (terms.Any(t => nature[t.CaseKey] is LoadNature.Permanent && t.Factor is > 0 and < 1))
            yield return new ProposalChange("observação", "—", "ação permanente com fator menor que 1,0: a NBR 8681 usa 1,0 quando ela é favorável; confirme com o usuário");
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

/// <summary>
/// Torre treliçada (triangular, quadrada ou de mais lados), reta ou afunilada, pela função do núcleo que a tela também usa
/// (<see cref="GeneratorEdits.Tower"/>). A diferença resume as barras por grupo, porque uma torre passa de mil barras.
/// </summary>
public sealed record TowerOp(int Lados, double LarguraBase, double LarguraTopo, double Altura, int Paineis, string Diagonal,
    string SecaoMontante, string SecaoDiagonal, string? SecaoHorizontal, string Material, double X = 0, double Y = 0, double Z = 0,
    string Apoio = "rotula") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var lines = Lines();
        var (leg, brace, horizontal, material) = Parts(d);
        var support = SetSupportOp.Type(Apoio);
        List<ProposalChange> changes =
        [
            new("torre nova", "—", $"{Lados} lados, face de {F(LarguraBase)} m na base e {F(LarguraTopo)} m no topo, {F(Altura)} m de altura em {Paineis} painéis, diagonais {Bracing() switch { TowerBracing.X => "em X", TowerBracing.Single => "simples (zigue-zague)", _ => "em K" }}, base no centro {P(new Vec3(X, Y, Z))} m"),
            new("montantes", "—", $"{lines.Count(l => l.Role == MemberRole.Column)} barras, {leg.Name}, {Label(material)}, contínuas"),
            new("diagonais", "—", $"{lines.Count(l => l.Role == MemberRole.Brace)} barras, {brace.Name}, rotuladas"),
            new("horizontais", "—", $"{lines.Count(l => l.Role == MemberRole.Beam)} barras, {horizontal.Name}, contínuas"),
        ];
        if (support != SupportType.None)
            changes.Add(new("pés das montantes", "—", $"{Lados} apoios, {SetSupportOp.Name(support)}"));
        changes.AddRange(LongLines(lines.Select(l => (l.Start, l.End))));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (leg, brace, horizontal, material) = Parts(d);
        return GeneratorEdits.Tower(new Vec3(X, Y, Z), Lados, LarguraBase, LarguraTopo, Altura, Paineis, Bracing(), leg, brace, horizontal,
            material, SetSupportOp.Type(Apoio));
    }

    private (Section Leg, Section Brace, Section Horizontal, Material Material) Parts(ModelDocument d)
    {
        Finite("Torre", X, Y, Z);
        var brace = ResolveSection(d, SecaoDiagonal);
        return (ResolveSection(d, SecaoMontante), brace, string.IsNullOrWhiteSpace(SecaoHorizontal) ? brace : ResolveSection(d, SecaoHorizontal),
            ResolveMaterial(d, Material));
    }

    private TowerBracing Bracing() => Plain(Diagonal ?? "") switch
    {
        "x" => TowerBracing.X,
        "simples" or "z" or "zigue-zague" or "ziguezague" => TowerBracing.Single,
        "k" or "v" => TowerBracing.K,
        _ => throw new ProposalException($"Diagonal \"{Diagonal}\" desconhecida: use x, simples ou k."),
    };

    private IReadOnlyList<GeneratorEdits.TrussLine> Lines()
    {
        try
        {
            return GeneratorEdits.TowerLines(new Vec3(X, Y, Z), Lados, LarguraBase, LarguraTopo, Altura, Paineis, Bracing());
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }
}

/// <summary>
/// Matriz polar das barras dadas (com os nós, apoios e o que mais a cópia da tela leva): <c>Copias</c> cópias, cada uma
/// girada mais <c>Angulo</c> graus em torno do eixo que passa por <c>Centro</c> na direção <c>Eixo</c> (vertical, se
/// omitido), pela mesma edição da tela (<see cref="DrawEdits.PolarArray"/>). Nós que caem sobre nós existentes se fundem.
/// </summary>
public sealed record PolarCopyOp(IReadOnlyList<int> Barras, int Copias, double Angulo, double[]? Centro = null, double[]? Eixo = null)
    : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (center, axis) = Check(d);
        return
        [
            new("cópia polar", "—", $"{Barras.Count} barra(s) {SteelCriterionOp.Ranges(Barras)} em {Copias} cópia(s), de {F(Angulo)}° em {F(Angulo)}° em torno do eixo {P(axis)} por {P(center)} m: até {Barras.Count * Copias} barras novas"
                // 1,5708 é 90° em radianos: ângulo tão pequeno num conjunto de cópias quase sempre veio na unidade errada
                + (Math.Abs(Angulo) < 2 * Math.PI + 1e-6 && Math.Abs(Angulo) > 0.1 ? $"; ângulo de {F(Angulo)}°: se veio em radianos, são {F(Math.Round(Angulo * 180 / Math.PI, 2))}°, confira se é isso mesmo" : "")),
        ];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (center, axis) = Check(d);
        return DrawEdits.PolarArray(new SelectionSet { Members = [.. Barras] }, center, axis, Angulo * Math.PI / 180, Copias);
    }

    private (Vec3 Center, Vec3 Axis) Check(ModelDocument d)
    {
        if (Barras is not { Count: > 0 })
            throw new ProposalException("Informe as barras a copiar (os números vêm de reacao_listar_barras).");
        foreach (var id in Barras)
            if (!d.Members.ContainsKey(id))
                throw new ProposalException($"Não existe a barra {id}.");
        if (Copias is < 1 or > 360)
            throw new ProposalException("Cópias: de 1 a 360.");
        Finite("Cópia polar", [Angulo, .. Centro ?? [], .. Eixo ?? []]);
        if (Math.Abs(Angulo) < 1e-9 || Math.Abs(Angulo) > 360)
            throw new ProposalException("O ângulo entre cópias (graus) não pode ser nulo nem passar de 360.");
        if (Centro is not (null or { Length: 3 }) || Eixo is not (null or { Length: 3 }))
            throw new ProposalException("Centro e eixo são [x, y, z].");
        var axis = Eixo is { } e ? new Vec3(e[0], e[1], e[2]) : new Vec3(0, 0, 1);
        if (axis.Length < 1e-9)
            throw new ProposalException("O eixo da cópia polar não pode ser nulo.");
        if (Math.Abs(Angulo * Copias) > 360 + 1e-6)
            throw new ProposalException("As cópias dão mais de uma volta: reduza o ângulo ou o número de cópias.");
        return (Centro is { } c ? new Vec3(c[0], c[1], c[2]) : Vec3.Zero, axis);
    }
}

/// <summary>
/// Viga mista de aço e concreto (NBR 8800:2024, Anexo L), como o gerador de prédio de aço grava: o critério de nome dado
/// guarda a laje (espessura acima da fôrma, f_ck, tipo e altura da fôrma, conector, escoramento) e cada barra guarda a
/// distância às vizinhas e os conectores entre o apoio e o meio do vão. O critério é criado se não existir; se existir,
/// a laje dele é trocada. Quem verifica é a fachada de aço.
/// </summary>
/// <param name="Laje">macica, perpendicular (nervuras da fôrma perpendiculares à viga) ou paralela.</param>
public sealed record CompositeBeamOp(IReadOnlyList<int> Barras, string Criterio, double Espessura, double Fck, double Distancia,
    int Conectores, string Laje = "perpendicular", double? AlturaForma = null, double DiametroConector = 0.019, double FuConector = 415,
    bool Escorada = false) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (slab, own) = Options(d);
        var old = CriterionEdits.Find(d, Criterio);
        string Text(IReadOnlyDictionary<string, string>? o) => o is null || !o.ContainsKey(Reacao.Codes.Design.CompositeBeamKeys.SlabThickness)
            ? "sem laje mista"
            : $"laje {o[Reacao.Codes.Design.CompositeBeamKeys.SlabThickness]} m, fck {o[Reacao.Codes.Design.CompositeBeamKeys.Fck]} MPa, tipo {o[Reacao.Codes.Design.CompositeBeamKeys.SlabKind]}";
        return
        [
            new($"critério {Criterio}", old is null ? "—" : Text(old.Options), Text(slab)),
            new($"barras {SteelCriterionOp.Ranges(Barras)}", "aço só",
                $"mistas, {F(Distancia)} m entre vigas, {Conectores} conector(es) do apoio ao meio do vão"),
        ];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (slab, own) = Options(d);
        var ids = Barras.Distinct().ToList();
        return new EditCommand("edit.criterionLink", doc =>
        {
            var old = CriterionEdits.Find(doc, Criterio);
            var criteria = old is null
                ? doc.DesignCriteria.Add(new DesignCriterion(Criterio, MaterialKind.Steel, new MemberDesign { Role = MemberRole.Beam }) { Options = slab })
                : doc.DesignCriteria.Replace(old, old with { Options = Merge(old.Options, slab) });
            doc = CriterionEdits.Link(ids, Criterio).Apply(doc with { DesignCriteria = criteria });
            var members = doc.Members;
            foreach (var id in ids)
            {
                var m = members[id];
                members = members.SetItem(id, m.With(criterion: (m.Criterion! with { Options = Merge(m.Criterion!.Options, own) }, m.Design)));
            }

            return doc with { Members = members };
        }, ids.Count, Criterio);
    }

    private static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string>? a, IReadOnlyDictionary<string, string> b)
    {
        var r = a is null ? new Dictionary<string, string>() : new Dictionary<string, string>(a);
        foreach (var (k, v) in b)
            r[k] = v;
        return r;
    }

    private (Dictionary<string, string> Slab, Dictionary<string, string> Own) Options(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("Informe as barras.");
        if (string.IsNullOrWhiteSpace(Criterio))
            throw new ProposalException("Informe o nome do critério da viga mista.");
        var missing = Barras.Where(id => !d.Members.ContainsKey(id)).ToList();
        if (missing.Count > 0)
            throw new ProposalException($"Barras inexistentes: {SteelCriterionOp.Ranges(missing)}.");
        var notSteel = Barras.Where(id => d.Members[id].Material.Kind != MaterialKind.Steel).ToList();
        if (notSteel.Count > 0)
            throw new ProposalException($"Barras {SteelCriterionOp.Ranges(notSteel)} não são de aço.");
        if (CriterionEdits.Find(d, Criterio) is { } c && c.Material != MaterialKind.Steel)
            throw new ProposalException($"O critério \"{Criterio}\" não é de aço.");
        var kind = Laje?.Trim().ToLowerInvariant() switch
        {
            "macica" or "maciça" => 1,
            "perpendicular" => 2,
            "paralela" => 3,
            _ => throw new ProposalException($"Laje \"{Laje}\": use macica, perpendicular ou paralela."),
        };
        if (kind != 1 && AlturaForma is not > 0)
            throw new ProposalException("A laje com fôrma de aço precisa da alturaForma (m).");
        if (!(Espessura > 0 && Espessura < 1))
            throw new ProposalException($"Espessura {F(Espessura)} m fora do esperado: informe em metros a espessura acima da fôrma.");
        if (!(Distancia > 0) || Conectores < 1)
            throw new ProposalException("Distância entre vigas (m) e número de conectores (≥ 1) precisam ser positivos.");
        if (!(DiametroConector > 0 && DiametroConector < 0.1))
            throw new ProposalException($"Diâmetro do conector {F(DiametroConector)} m: informe em metros (ex. 0.019).");
        string S(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var slab = new Dictionary<string, string>
        {
            [Reacao.Codes.Design.CompositeBeamKeys.SlabThickness] = S(Espessura),
            [Reacao.Codes.Design.CompositeBeamKeys.Fck] = S(Fck),
            [Reacao.Codes.Design.CompositeBeamKeys.SlabKind] = S(kind),
            [Reacao.Codes.Design.CompositeBeamKeys.FormHeight] = S(kind == 1 ? 0 : AlturaForma!.Value),
            [Reacao.Codes.Design.CompositeBeamKeys.StudDiameter] = S(DiametroConector),
            [Reacao.Codes.Design.CompositeBeamKeys.StudFu] = S(FuConector),
            [Reacao.Codes.Design.CompositeBeamKeys.Shored] = Escorada ? "true" : "false",
        };
        var own = new Dictionary<string, string>
        {
            [Reacao.Codes.Design.CompositeBeamKeys.BeamSpacing] = S(Distancia),
            [Reacao.Codes.Design.CompositeBeamKeys.StudCount] = S(Conectores),
        };
        try
        {
            Reacao.Codes.Design.CompositeBeamCriteria.FromOptions(Merge(slab, own));
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            throw new ProposalException(e.Message);
        }

        return (slab, own);
    }
}

/// <summary>
/// Diafragma rígido no plano de cada piso (laje que trava os nós no próprio plano), como o gerador de prédio grava: um
/// por cota, com todos os nós daquela altura; o de mesmo nome ("Piso z") é trocado.
/// </summary>
public sealed record DiaphragmOp(IReadOnlyList<double> Cotas) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d) =>
        [.. Levels(d).Select(l => new ProposalChange(l.Name, d.Diaphragms.Any(x => x.Name == l.Name) ? "diafragma existente" : "—",
            $"diafragma rígido com {l.Nodes.Count} nós"))];

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var levels = Levels(d);
        return new EditCommand("edit.rigidDiaphragm", doc => doc with
        {
            Diaphragms = doc.Diaphragms.RemoveAll(x => levels.Any(l => l.Name == x.Name)).AddRange(levels),
        }, levels.Count);
    }

    private List<RigidDiaphragm> Levels(ModelDocument d)
    {
        if (Cotas is null || Cotas.Count == 0)
            throw new ProposalException("Informe as cotas (m) dos pisos.");
        var list = new List<RigidDiaphragm>();
        foreach (var z in Cotas.Distinct())
        {
            var nodes = d.Nodes.Values.Where(n => Math.Abs(n.Z - z) < DrawEdits.MergeTolerance).ToList();
            if (nodes.Count < 2)
                throw new ProposalException($"Na cota {F(z)} m há {nodes.Count} nó(s): o diafragma precisa de pelo menos dois.");
            list.Add(new RigidDiaphragm($"Piso {F(z)}", nodes));
        }

        return list;
    }
}
