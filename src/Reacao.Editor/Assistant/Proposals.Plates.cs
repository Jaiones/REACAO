using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Acrescenta uma laje ou uma parede (formato 17, ADR 0241) pelo contorno: <c>Contorno</c> com os cantos [x, y, z] em m,
/// <c>Espessura</c> em m, <c>Material</c> do modelo ou do catálogo, <c>Malha</c> em m e <c>Elemento</c> "laje" ou "parede". A
/// parede precisa estar num plano vertical (quem confere é o <see cref="Plate.Validate"/>). A malha é gerada no cálculo.
/// </summary>
public sealed record PlateOp(IReadOnlyList<double[]> Contorno, double Espessura, string Material, double Malha = 0.5,
    string Elemento = "laje", string? Alinhamento = null) : ProposalOperation
{
    /// <summary>
    /// Onde o contorno fica na espessura, só para o desenho (formato 52): <c>topo</c> (face de cima no contorno, a laje desce,
    /// como a laje com o topo no nível do pavimento), <c>meio</c> (padrão) ou <c>base</c>.
    /// </summary>
    private bool? AtTop => Alinhamento switch
    {
        null or "meio" => null,
        "topo" => true,
        "base" => false,
        _ => throw new ProposalException($"Alinhamento \"{Alinhamento}\" desconhecido: use topo, meio ou base."),
    };

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var outline = Outline();
        Probe(d);
        var kind = Kind() == PlateKind.Wall ? "parede" : "laje";
        return [new ProposalChange($"{kind} nova", "—",
            $"{outline.Count} cantos {string.Join(" ", outline.Select(P))}; espessura {F(Espessura)} m" +
            (Espessura > 2 ? " (acima de 2 m: confira se não veio em cm)" : "") + "; " +
            $"{Label(ResolveMaterial(d, Material))}; malha {F(Malha)} m" + (AtTop switch { true => "; contorno na face de cima", false => "; contorno na face de baixo", _ => "" }))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var add = PlateEdits.AddPlate(Outline(), new PlateSpec(Espessura, ResolveMaterial(d, Material), Malha), kind: Kind());
        if (AtTop is not { } top)
            return add;
        return new EditCommand(add.NameKey, doc =>
        {
            var next = add.Apply(doc);
            var plate = next.Plates[next.Plates.Keys.Max()];
            // pelo lado da normal do contorno: a laje já vem com a normal para cima
            var up = PlaneGeometry.Normal(plate.Outline).Z >= 0;
            return next with { Plates = next.Plates.SetItem(plate.Id, plate with { Alignment = top == up ? PlateAlignment.Top : PlateAlignment.Bottom }) };
        }, add.Args);
    }

    // Aplica numa cópia para recusar já na proposta o contorno torto ou a parede fora do prumo.
    private void Probe(ModelDocument d)
    {
        try
        {
            ToEdit(d).Apply(d);
        }
        catch (InvalidOperationException e)
        {
            throw new ProposalException(e.Message.StartsWith("plate.error.", StringComparison.Ordinal) ? e.Message switch
            {
                "plate.error.points" => "O contorno precisa de pelo menos 3 cantos.",
                "plate.error.values" => "Espessura e malha precisam ser maiores que zero.",
                "plate.error.collinear" => "Os cantos do contorno estão alinhados.",
                _ => "Os cantos do contorno não estão no mesmo plano.",
            } : e.Message);
        }
    }

    private List<Vec3> Outline()
    {
        if (Contorno is null || Contorno.Any(p => p is not { Length: 3 }))
            throw new ProposalException("Cada canto do contorno é [x, y, z] em m.");
        Finite("Contorno", [.. Contorno.SelectMany(p => p), Espessura, Malha]);
        return [.. Contorno.Select(p => new Vec3(p[0], p[1], p[2]))];
    }

    private PlateKind Kind() => Plain(Elemento) switch
    {
        "laje" or "slab" or "" => PlateKind.Slab,
        "parede" or "wall" => PlateKind.Wall,
        _ => throw new ProposalException($"Elemento \"{Elemento}\" desconhecido: use laje ou parede."),
    };
}

/// <summary>
/// Troca a cor de um caso de carga (formato 17, ADR 0241): <c>Cor</c> em #RRGGBB, ou nula para voltar à cor automática.
/// </summary>
public sealed record CaseColorOp(string Caso, string? Cor) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Case(d);
        return [new ProposalChange($"cor do caso {c.Name}", c.Color ?? "automática", Value() ?? "automática")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var key = Case(d).Key;
        var color = Value();
        return new EditCommand("edit.setCaseColor", doc =>
        {
            var c = doc.LoadCases.Single(x => x.Key == key);
            return doc with { LoadCases = doc.LoadCases.Replace(c, c with { Color = color }) };
        }, Caso);
    }

    private LoadCaseEntry Case(ModelDocument d) =>
        d.LoadCases.FirstOrDefault(c => Plain(c.Name) == Plain(Caso))
        ?? throw new ProposalException($"Caso \"{Caso}\" não está no modelo.");

    private string? Value()
    {
        if (string.IsNullOrWhiteSpace(Cor) || Plain(Cor) is "automatica" or "auto")
            return null;
        return LayerEdits.IsColor(Cor.Trim()) ? Cor.Trim().ToUpperInvariant()
            : throw new ProposalException($"Cor \"{Cor}\" inválida: use #RRGGBB (por exemplo #FF8800) ou automática.");
    }
}

/// <summary>
/// Abertura numa laje pelo contorno [x, y, z] em m, como a ferramenta da tela: vai para a menor laje cujo plano tem os
/// cantos, dentro do contorno e fora das aberturas que já existem.
/// </summary>
public sealed record OpeningOp(IReadOnlyList<double[]> Contorno) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (outline, plate) = Check(d);
        return [new ProposalChange($"laje {plate}, abertura nova", "—", $"{outline.Count} cantos {string.Join(" ", outline.Select(P))}")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => PlateEdits.AddOpening(Check(d).Outline);

    private (List<Vec3> Outline, int Plate) Check(ModelDocument d)
    {
        if (Contorno is null || Contorno.Any(p => p is not { Length: 3 }))
            throw new ProposalException("Cada canto da abertura é [x, y, z] em m.");
        Finite("Contorno", [.. Contorno.SelectMany(p => p)]);
        List<Vec3> outline = [.. Contorno.Select(p => new Vec3(p[0], p[1], p[2]))];
        var (plate, problem) = PlateEdits.OpeningTarget(d, outline);
        return plate is { } id ? (outline, id) : throw new ProposalException(problem switch
        {
            "plate.error.points" => "A abertura precisa de pelo menos 3 cantos.",
            "plate.error.collinear" => "Os cantos da abertura estão alinhados.",
            _ => "Nenhuma laje contém a abertura: os cantos precisam estar no plano de uma laje, dentro do contorno e fora das outras aberturas.",
        });
    }
}

/// <summary>Carga por área (kN/m²) em lajes, num caso que já existe, na vertical global (Z para cima: peso é negativo).</summary>
public sealed record PlateLoadOp(string Caso, IReadOnlyList<int> Lajes, double Valor) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Check(d);
        return [.. Lajes.Distinct().Select(id => new ProposalChange($"caso {c.Name}, laje {id}, carga por área", "—", $"{F(Valor)} kN/m² em Z" + (Math.Abs(Valor) > 100 ? " (valor alto para kN/m²: confira se não veio em N/m² ou kgf/m²)"
                : Valor != 0 && Math.Abs(Valor) < 0.05 ? " (valor baixo para kN/m²: confira se não veio em MPa ou kN/cm²)" : "") + UpwardWarning(c, Valor)))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var c = Check(d);
        var edits = Lajes.Distinct().Select(id => PlateEdits.AddPlatePressure(id, c.Key, Valor)).ToList();
        return new EditCommand("edit.addPlatePressure", doc => edits.Aggregate(doc, (x, e) => e.Apply(x)), Lajes[0]);
    }

    private LoadCaseEntry Check(ModelDocument d)
    {
        var c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, Caso, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\". Crie antes com acrescentar_caso.");
        if (Lajes is not { Count: > 0 })
            throw new ProposalException("Informe as lajes.");
        foreach (var id in Lajes)
        {
            if (!d.Plates.ContainsKey(id))
                throw new ProposalException($"A laje {id} não existe.");
        }

        Finite("Carga por área", Valor);
        if (Valor == 0)
            throw new ProposalException("Carga por área nula.");
        return c;
    }
}

/// <summary>
/// Pano de carga pelo contorno [x, y, z] em m (sem rigidez: leva a carga por área às barras do plano), como a ferramenta
/// da tela. <c>Vao</c> [x, y, z] faz o pano numa direção; sem ele, duas direções. É onde o gerar_vento põe as pressões; a
/// carga por área opcional vai em <c>Caso</c> com <c>Valor</c> em kN/m² na vertical global (peso negativo).
/// </summary>
public sealed record PanelOp(IReadOnlyList<double[]> Contorno, double[]? Vao = null, string? Caso = null, double Valor = 0,
    IReadOnlyList<int>? Barras = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (outline, span, c) = Check(d);
        List<ProposalChange> changes = [new ProposalChange("pano de carga novo", "—", $"{outline.Count} cantos {string.Join(" ", outline.Select(P))}; " +
            (span is { } v ? $"numa direção {P(v)}" : "duas direções") + (c is null ? "" : $"; caso {c.Name}: {F(Valor)} kN/m² em Z") +
            (Barras is { Count: > 0 } b ? $"; carga só nas barras {SteelCriterionOp.Ranges(b)}" : ""))];
        if (Barras is { Count: > 0 })
            return changes; // com a lista, quem escolhe as barras é o usuário
        // Canto digitado na altura do pilar, e não na da terça: as terças ficam fora do plano e a carga vai toda para uma só.
        var off = Reacao.Core.Preprocessing.PanelLoadDistribution.OffPlane(ModelBridge.ToModel(d),
            new LoadPanel(0, [.. outline.Select(p => new Vector3(p.X, p.Y, p.Z))]));
        if (off.Count > 0)
            changes.Add(new ProposalChange("aviso", "—", $"{off.Count} barra(s) dentro do contorno ficam fora do plano do pano (até {off.Max(o => o.Offset) * 1000:0} mm) e não recebem carga: confira a altura dos cantos (barras {string.Join(", ", off.Take(8).Select(o => o.Member.Id))})"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (outline, span, c) = Check(d);
        var add = PanelEdits.Add(outline, span is null ? PanelDistribution.TwoWay : PanelDistribution.OneWay, span, c?.Key, Valor);
        if (Barras is not { Count: > 0 } members)
            return add;
        var list = members.Distinct().ToList();
        return new EditCommand(add.NameKey, doc =>
        {
            var next = add.Apply(doc);
            var id = next.LoadPanels.Keys.Max();
            return next with { LoadPanels = next.LoadPanels.SetItem(id, next.LoadPanels[id] with { Members = list }) };
        }, add.Args);
    }

    private (List<Vec3> Outline, Vec3? Span, LoadCaseEntry? Case) Check(ModelDocument d)
    {
        if (Contorno is null || Contorno.Any(p => p is not { Length: 3 }))
            throw new ProposalException("Cada canto do pano é [x, y, z] em m.");
        if (Vao is not (null or { Length: 3 }))
            throw new ProposalException("A direção do vão é [x, y, z].");
        Finite("Pano", [.. Contorno.SelectMany(p => p), .. Vao ?? [], Valor]);
        List<Vec3> outline = [.. Contorno.Select(p => new Vec3(p[0], p[1], p[2]))];
        Vec3? span = Vao is { } v ? new Vec3(v[0], v[1], v[2]) : null;
        if (PanelEdits.Problems(outline, span is null ? PanelDistribution.TwoWay : PanelDistribution.OneWay, span) is { Count: > 0 } problems)
            throw new ProposalException(problems[0]);
        if (Barras is { Count: > 0 } && Barras.Where(id => !d.Members.ContainsKey(id)).ToList() is { Count: > 0 } missing)
            throw new ProposalException($"Barras inexistentes: {SteelCriterionOp.Ranges(missing)}.");
        if (Barras is { Count: 0 })
            throw new ProposalException("A lista de barras do pano está vazia: deixe-a de fora para a carga ir às barras do plano.");
        LoadCaseEntry? c = null;
        if (Caso is not null || Valor != 0)
        {
            c = d.LoadCases.FirstOrDefault(x => string.Equals(x.Name, Caso, StringComparison.OrdinalIgnoreCase))
                ?? throw new ProposalException($"Não existe o caso de carga \"{Caso}\". Crie antes com acrescentar_caso.");
            if (Valor == 0)
                throw new ProposalException("Com caso, informe o valor da carga por área.");
        }

        return (outline, span, c);
    }
}
