using System.Runtime.CompilerServices;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

// Passos que a conversa do IFC ao memorial (IfcToPdfConversationTests) mandava fazer na tela (pedido do coordenador, 26/12):
// cada um é a mesma edição do botão da tela, e só entra depois da aprovação.

/// <summary>
/// Análise de 2ª ordem pelo P-Delta, a opção dos critérios do cálculo (<see cref="CriteriaEdits.SetPDelta"/>). Com
/// <c>RigidezUnica</c>, uma rigidez geométrica só (a da combinação de maior carga vertical), mais rápida e aproximada.
/// </summary>
public sealed record SecondOrderOp(bool PDelta = true, bool? RigidezUnica = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var now = d.Analysis.PDelta;
        var single = RigidezUnica ?? now.SingleGeometricStiffness;
        List<ProposalChange> changes =
        [
            new("análise das combinações", Text(now.Enabled, now.SingleGeometricStiffness), Text(PDelta, single)),
        ];
        // A NBR 8800 (4.10.7.1.2) e a NBR 6118 (15.7) pedem as imperfeições junto com a 2ª ordem: o P-Delta sozinho não basta.
        if (PDelta && d.Analysis.Imperfection is null && !d.LoadCases.Any(c => c.Imperfection is not null))
            changes.Add(new("observação", "—", "o modelo não tem imperfeição geométrica (desaprumo) nem forças nocionais: pergunte ao usuário se deve entrar (definir_imperfeicao h/333)"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => CriteriaEdits.SetPDelta(enabled: PDelta, singleGeometricStiffness: RigidezUnica);

    private static string Text(bool on, bool single) => !on ? "linear (1ª ordem)" : single ? "P-Delta com uma rigidez geométrica só" : "P-Delta em cada combinação";
}

/// <summary>
/// Sapatas isoladas pré-dimensionadas pelo programa, como o ajuste da janela de Fundações (<see cref="FoundationChecks.Resize"/>,
/// <see cref="Codes.Concrete.Foundations.FoundationDesigner.Resize"/>): cada apoio sem fundação (ou só os <c>Nos</c>) recebe
/// a sapata mais econômica que atende com as reações do cálculo, de altura constante ou piramidal; as sapatas isoladas gravadas
/// que não atendem ou têm folga passam pela mesma busca. <c>Solo</c> (kPa), <c>Fck</c> (MPa) e <c>Aterro</c> (m)
/// são do usuário; os lados do pilar saem da seção, ou de <c>Pilar</c> [ap, bp] em m (no aço, a placa de base).
/// </summary>
public sealed record SizeFootingsOp(double Solo, double Fck, double? Aterro = null, int[]? Nos = null, double[]? Pilar = null,
    double Cobrimento = 0.05) : ProposalOperation
{
    private static readonly ConditionalWeakTable<ModelDocument, Dictionary<string, (List<Foundation> Made, List<string> Notes)>> Cache = new();

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (made, notes) = Run(d);
        var old = d.Foundations.ToDictionary(f => f.Id);
        return
        [
            .. made.Select(f => new ProposalChange($"sapata {f.Id} no nó {f.Columns[0].Node}",
                old.TryGetValue(f.Id, out var o) ? Size(o) : "—",
                $"{Size(f)}, pré-dimensionada pelo programa (solo {F(Solo)} kPa, fck {F(Fck)} MPa{(Aterro is { } h ? $", aterro {F(h)} m" : "")})")),
            .. notes.Select(n => new ProposalChange("observação", "—", n)),
        ];
    }

    // Piramidal: altura da borda/altura junto ao pilar.
    private static string Size(Foundation f) => $"{F(f.A)} × {F(f.B)} × {(f.IsSloped ? F(f.EdgeHeight!.Value) + "/" : "")}{F(f.H)} m";

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (made, _) = Run(d);
        return new EditCommand("edit.sizeFootings", doc =>
        {
            foreach (var f in made)
                doc = FoundationEdits.Set(f).Apply(doc);
            return doc;
        }, made.Count);
    }

    private (List<Foundation> Made, List<string> Notes) Run(ModelDocument d)
    {
        // Os mesmos limites da proposta fundacao: solo em kPa, fck nas classes da NBR 6118.
        if (Fck is < 20 or > 90)
            throw new ProposalException($"fck {F(Fck)} MPa fora das classes da NBR 6118 (C20 a C90): confira a unidade (MPa).");
        if (!(Solo >= 20 && double.IsFinite(Solo)))
            throw new ProposalException($"Solo {F(Solo)} kPa: informe a tensão admissível do solo em kPa (2 kgf/cm² ≈ 196 kPa); se o usuário não deu, pergunte.");
        if (Aterro is { } fill && !(fill >= 0 && fill < 10))
            throw new ProposalException($"Aterro {F(fill)} m: informe a altura de terra sobre a sapata em metros (0 se não houver).");
        if (Pilar is not (null or { Length: 2 }) || Pilar is { } given && given.Any(v => !(v > 0.05 && v < 3)))
            throw new ProposalException("Pilar é [ap, bp] em metros (lados do pilar ou da placa de base).");
        var key = $"{Solo}|{Fck}|{Aterro}|{string.Join(",", Nos ?? [])}|{string.Join(",", Pilar ?? [])}|{Cobrimento}";
        var byDoc = Cache.GetOrCreateValue(d);
        lock (byDoc)
        {
            if (byDoc.TryGetValue(key, out var cached))
                return cached;
            var set = AssistantReports.Analyze(d);
            if (set.Model is null || !set.States.Any(s => s.Kind == ResultKind.Combination))
                throw new ProposalException("O modelo não calcula ou não tem combinações: as sapatas saem das reações das combinações. Gere as combinações antes.");
            if (Nos?.FirstOrDefault(n => !d.Supports.ContainsKey(n)) is var free and > 0)
                throw new ProposalException($"O nó {free} não tem apoio: a sapata vai sob um pilar apoiado.");
            var model = ModelBridge.ToModel(d);
            var held = d.Foundations.SelectMany(f => f.Columns.Select(c => c.Node)).ToHashSet();
            var strips = StripFootingChecks.FoundedNodes(model);
            var wanted = (Nos ?? [.. d.Supports.Keys.Where(n => !held.Contains(n) && !strips.ContainsKey(n))]).Distinct().Order().ToList();
            var notes = new List<string>();
            var next = FoundationEdits.NextId(d);
            var fresh = new List<Foundation>();
            foreach (var node in wanted.Where(n => !held.Contains(n)))
            {
                if (Column(model, node) is not { } col)
                {
                    notes.Add($"nó {node}: sem os lados do pilar (seção sem medidas): pergunte ao usuário e repita com pilar [ap, bp]");
                    continue;
                }

                // Medidas só de partida: a busca dimensiona do zero.
                fresh.Add(new Foundation(next++, FoundationKind.Footing, [new FoundationColumn(node, col.Ap, col.Bp)], col.Ap + 0.3, col.Bp + 0.3, 0.3,
                    Cobrimento, Fck * 1000) { SoilPressure = Solo, FillHeight = Aterro });
            }

            // As gravadas dos nós pedidos também passam pelo ajuste (só sapata isolada de um pilar).
            model.Foundations = [.. model.Foundations.Select(f => f.Kind == FoundationKind.Footing && f.Columns.Count == 1 && wanted.Contains(f.Columns[0].Node)
                ? f with { SoilPressure = f.SoilPressure ?? Solo, FillHeight = f.FillHeight ?? Aterro } : f), .. fresh];
            var asked = model.Foundations.Where(f => fresh.Contains(f) || f.Columns.Count > 0 && wanted.Contains(f.Columns[0].Node)).Select(f => f.Id).ToHashSet();
            var resized = FoundationChecks.Resize(model, set, only: asked).ToDictionary(r => r.Before.Id);
            var made = new List<Foundation>();
            foreach (var f in model.Foundations.Where(f => fresh.Contains(f) || resized.ContainsKey(f.Id) && wanted.Contains(f.Columns[0].Node)))
            {
                if (!resized.TryGetValue(f.Id, out var r))
                {
                    made.Add(f); // já é a mais econômica
                    continue;
                }

                if (!r.Ok)
                    notes.Add($"sapata no nó {f.Columns[0].Node}: não fecha até 6 m de lado ({r.Check.Governing?.Title}); pede bloco sobre estacas ou outra solução, que o usuário escolhe na janela de Fundações");
                else
                    made.Add(r.After);
            }

            var after = made.ToDictionary(f => f.Id);
            notes.AddRange(FoundationChecks.Overlaps(model, model.Foundations.Select(f => after.GetValueOrDefault(f.Id) ?? f)).Where(o => after.ContainsKey(o.A) || after.ContainsKey(o.B))
                .Select(o => $"sapatas {o.A} e {o.B} se invadem em planta mesmo estreitadas: pedem uma sapata associada, que o usuário escolhe na janela de Fundações"));
            if (made.Count == 0 && notes.Count == 0)
                throw new ProposalException("Todos os apoios já têm fundação e as sapatas isoladas gravadas já são as mais econômicas: não há o que dimensionar.");
            return byDoc[key] = (made, notes);
        }
    }

    // Lados do pilar no apoio: os que o usuário deu, senão o retângulo da seção do pilar.
    private (double Ap, double Bp)? Column(StructuralModel model, int node)
    {
        if (Pilar is [var ap, var bp])
            return (ap, bp);
        var column = model.Members.Where(m => (m.Start.Id == node || m.End.Id == node) && Math.Abs(m.End.Z - m.Start.Z) > 0.5 * m.Length)
            .FirstOrDefault();
        return column?.Section.Bounds is { } s ? (Math.Round(s.ZMax - s.ZMin, 3), Math.Round(s.YMax - s.YMin, 3)) : null;
    }
}

/// <summary>
/// Dados da vibração do piso (NBR 8800:2024, Anexo I) nas vigas mistas: largura do piso, amortecimento, limite de aceleração
/// de pico (fração de g) e massa do piso (kg/m², opcional; sem ela sai das cargas). A laje e a distância entre vigas vêm do
/// critério da viga mista (<see cref="CompositeBeamOp"/>). Quem verifica é a fachada de aço.
/// </summary>
public sealed record FloorVibrationOp(IReadOnlyList<int> Barras, double LarguraPiso, double? Amortecimento = null, double? AceleracaoLimite = null,
    double? MassaPiso = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var own = Options(d);
        return [new ProposalChange($"barras {SteelCriterionOp.Ranges(Barras)}, vibração do piso", "sem dados",
            $"piso de {F(LarguraPiso)} m de largura, amortecimento {F(Amortecimento ?? 0.02)}, aceleração limite {F(AceleracaoLimite ?? 0.05)} m/s²"
            + (MassaPiso is { } m ? $", massa {F(m)} kg/m²" : ", massa pelas cargas"))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var own = Options(d);
        var ids = Barras.Distinct().ToList();
        return new EditCommand("edit.criterionLink", doc =>
        {
            var members = doc.Members;
            foreach (var id in ids)
            {
                var m = members[id];
                var options = m.Criterion!.Options is { } o ? new Dictionary<string, string>(o) : [];
                foreach (var (k, v) in own)
                    options[k] = v;
                members = members.SetItem(id, m.With(criterion: (m.Criterion! with { Options = options }, m.Design)));
            }

            return doc with { Members = members };
        }, ids.Count);
    }

    private Dictionary<string, string> Options(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("Informe as vigas do piso.");
        if (Barras.FirstOrDefault(id => !d.Members.ContainsKey(id)) is var missing and > 0)
            throw new ProposalException($"Não existe a barra {missing}.");
        var model = ModelBridge.ToModel(d);
        var byId = model.Members.ToDictionary(m => m.Id);
        // A conta do Anexo I usa a inércia da viga mista: sem a laje mista no critério ela não sai.
        var plain = Barras.Where(id => d.Members[id].Criterion is null
            || !model.EffectiveDesignOptions(byId[id]).ContainsKey(CompositeBeamKeys.SlabThickness)).ToList();
        if (plain.Count > 0)
            throw new ProposalException($"Barras {SteelCriterionOp.Ranges(plain)} não são vigas mistas: a vibração do Anexo I usa a laje e a distância entre vigas da viga mista. "
                + "Pergunte ao usuário se a laje trabalha junto (conectores) e proponha viga_mista antes.");
        if (!(LarguraPiso > 0.5 && LarguraPiso < 200))
            throw new ProposalException($"Largura do piso {F(LarguraPiso)} m: informe em metros a largura do piso na direção das vigas principais (n_p·L_p, Anexo I).");
        if (Amortecimento is { } z && !(z > 0 && z < 0.2))
            throw new ProposalException($"Amortecimento {F(z)}: é a fração do crítico (0,02 a 0,05 em pisos de escritório e residência).");
        if (AceleracaoLimite is { } a && !(a > 0.005 && a < 2))
            throw new ProposalException($"Aceleração limite {F(a)}: é a aceleração de pico em m/s² da Tabela I.3 da NBR 8800 (0,05 é 0,5 % de g, de escritório e residência); em fração de g, multiplique por 9,81.");
        if (MassaPiso is { } mass && !(mass > 10 && mass < 3000))
            throw new ProposalException($"Massa do piso {F(mass)}: informe em kg/m².");
        string S(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var own = new Dictionary<string, string> { [VibrationKeys.FloorWidth] = S(LarguraPiso) };
        if (Amortecimento is { } damping) own[VibrationKeys.Damping] = S(damping);
        if (AceleracaoLimite is { } peak) own[VibrationKeys.PeakLimit] = S(peak);
        if (MassaPiso is { } floor) own[VibrationKeys.FloorMass] = S(floor);
        return own;
    }
}

/// <summary>
/// Planta de arquitetura como máscara (DWG, DXF ou IFC), como Arquivo > Máscara (<see cref="UnderlayEdits.Add"/>).
/// <c>Arquivo</c> é o caminho absoluto que o usuário deu; <c>Escala</c> converte a unidade do desenho para metros (IFC lê a
/// unidade do arquivo: 1); <c>Origem</c> [x, y, z] em m.
/// </summary>
public sealed record UnderlayOp(string Arquivo, double? Escala = null, double[]? Origem = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var u = Build();
        return [new ProposalChange("máscara", "—", $"{Path.GetFileName(u.Path)}, escala {F(u.Scale)}, origem ({F(u.Origin[0])}; {F(u.Origin[1])}; {F(u.Origin[2])}) m")];
    }

    internal override EditCommand ToEdit(ModelDocument d) => UnderlayEdits.Add(Build());

    private ModelUnderlay Build()
    {
        if (string.IsNullOrWhiteSpace(Arquivo) || !Path.IsPathFullyQualified(Arquivo))
            throw new ProposalException("O arquivo da máscara é o caminho absoluto que o usuário indicou.");
        if (!File.Exists(Arquivo))
            throw new ProposalException($"O arquivo \"{Arquivo}\" não existe: confira o caminho com o usuário.");
        var ext = Path.GetExtension(Arquivo).ToLowerInvariant();
        if (ext is not (".dwg" or ".dxf" or ".ifc"))
            throw new ProposalException($"Máscara \"{ext}\": use DWG, DXF ou IFC.");
        // No DWG/DXF a unidade não vem segura no arquivo: mm, cm ou m mudam a planta mil vezes.
        if (ext != ".ifc" && Escala is null)
            throw new ProposalException("No DWG e no DXF a escala vem do usuário (desenho em mm: 0.001; em cm: 0.01; em m: 1): pergunte em que unidade a planta foi desenhada.");
        var scale = Escala ?? 1;
        if (!(scale > 0 && scale <= 1000))
            throw new ProposalException($"Escala {F(scale)}: é o fator do desenho para metros (mm = 0.001).");
        if (Origem is not (null or { Length: 3 }))
            throw new ProposalException("Origem é [x, y, z] em metros.");
        var o = Origem ?? [0, 0, 0];
        Finite("Origem da máscara", o[0], o[1], o[2]);
        return new ModelUnderlay(Arquivo, scale, [0, 0], o);
    }
}
