using System.Globalization;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Aisc;
using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using AngleSection = Reacao.Catalogs.Sections.AngleSection;
using CircularTubeSection = Reacao.Catalogs.Sections.CircularTubeSection;
using ColdFormedLippedChannelSection = Reacao.Catalogs.Sections.ColdFormedLippedChannelSection;
using RectangularTubeSection = Reacao.Catalogs.Sections.RectangularTubeSection;
using RectangleSection = Reacao.Catalogs.Sections.RectangleSection;
using TaperedChannelSection = Reacao.Catalogs.Sections.TaperedChannelSection;
using TaperedISection = Reacao.Catalogs.Sections.TaperedISection;
using MonosymmetricISection = Reacao.Catalogs.Sections.MonosymmetricISection;
using CatalogI = Reacao.Catalogs.Sections.ISection;
using CatalogTee = Reacao.Catalogs.Sections.TeeSection;
using CompositeConnection = Reacao.Catalogs.Profiles.CompositeConnection;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;
using Reacao.Codes.Methods;

namespace Reacao.Codes.Design;

/// <summary>
/// Fachada de dimensionamento pela NBR 8800:2024 (roteiro 4.1a, ADR 0200). Primeira parte: perfis I e H de mesas
/// paralelas, laminados ou soldados, de catálogo, em pé (eixo x do perfil no y local) ou deitados; tubos circulares e retangulares,
/// em pé ou deitados. Verifica esbeltez (5.2.8 e
/// 5.3.4), tração (5.2), compressão (5.3), flexão nos dois eixos (5.4.2 e Anexo D), cortante nos dois eixos (5.4.3) e
/// a interação (5.5.1.2), no pior caso entre as combinações últimas e as seções que a fonte de esforços dá. As demais
/// seções e a NBR 14762 voltam como não verificadas, com o motivo.
/// </summary>
public sealed class SteelMemberDesigner(INetSections? netSections = null) : IMemberDesigner
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Lazy<Reacao.Core.Preprocessing.AnalysisModel?>> Loaded = new();

    /// <inheritdoc />
    public IReadOnlyList<MemberCheckResult> Check(
        StructuralModel model,
        IDesignForces forces,
        IReadOnlyCollection<int>? memberIds = null,
        CancellationToken cancellationToken = default,
        Action? memberChecked = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        // Cargas dos panos levadas às barras, para a massa do piso da vibração; montado só se alguma viga precisar.
        // O mesmo cálculo serve a todas as verificações: a troca pelo perfil mais leve verifica dezenas de modelos que só mudam
        // de perfil, e refazia a divisão dos panos em cada um (minutos num prédio de 6 pavimentos).
        var loaded = Loaded.GetValue(forces.Analysis, _ => new(() => Reacao.Core.Preprocessing.AnalysisModel.IsNeeded(model) ? Reacao.Core.Preprocessing.AnalysisModel.Build(model) : null));
        var columns = new Lazy<ColumnDrift.Lines>(() => new ColumnDrift.Lines(model));
        var cranes = new Lazy<Dictionary<int, double>>(() => ColumnDrift.CraneLevels(model));
        var net = netSections is null ? null : new ContinuousEnds(model, netSections);
        // A contenção é da NBR 8800: a peça travada em perfil formado a frio fica fora.
        var bracing = new LateralBracing(model, forces, ultimate, section => FlangeOf(section), m => m.Material.Kind == MaterialKind.Steel && Profile(m.Section) is ({ } shape, { } family)
            && (family.Fabrication != Fabrication.ColdFormed || shape.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube));
        return MemberChecksRunner.Each(model, memberIds, cancellationToken, memberChecked, member => bracing.With(member, Own(member),
            (only, names) => CheckMember(member, model.EffectiveDesign(member), model.EffectiveDesignOptions(member), only, names, DesignPiece.Of(model, member, out _), net)));

        MemberCheckResult Own(Member member)
        {
            var piece = DesignPiece.Of(model, member, out var pieceNote);
            // Tirante só de tração: a compressão que sobra (par de contraventamento frouxo mantido com meia rigidez,
            // ADR 00191) não é esforço de projeto da barra; o N negativo vira zero.
            var slack = member.AxialLimit == AxialLimit.TensionOnly
                && ultimate.Any(c => forces.Stations(member.Id, c).Any(f => f.N < 0));
            MemberCheckResult result;
            try
            {
                var crossed = piece is null ? CrossedLength(model, member, forces, ultimate) : null;
                result = CheckMember(member, model.EffectiveDesign(member), model.EffectiveDesignOptions(member), slack ? new TensionOnlyForces(forces) : forces, ultimate, piece, net, crossed?.Length,
                    piece is null ? InteriorReaction(model, member, forces) : null);
                if (crossed is { } x && result.Checks.Count > 0)
                    result = result with { Notes = result.Notes.Append(x.Note).ToList() };
            }
            catch (NotSupportedException e)
            {
                // Limite de aplicação achado no meio da verificação (por exemplo D.2.8 na resistência de um trecho): a barra
                // fica sem verificação, com o motivo, em vez de derrubar a verificação do modelo inteiro.
                result = Refuse(member, SteelDesignCode.Nbr8800, "FORA_DO_ALCANCE_DA_NORMA", $"Seção \"{member.Section.Name}\": {e.Message}");
            }

            result = NegligibleAxialSlenderness(result, model.EffectiveDesign(member).Role);
            if (slack)
                result = result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "TIRANTE_SO_TRACAO", "Barra só de tração: a compressão das combinações (par de contraventamento frouxo mantido com metade da rigidez) não é verificada; N < 0 entra como zero.")).ToList() };
            if (pieceNote is not null)
                result = result with { Notes = result.Notes.Append(pieceNote).ToList() };
            if (result.Checks.Count > 0 && SagRods(model.EffectiveDesign(member), piece, net, piece?.Length ?? member.Length) is { Count: > 0 } sag)
                result = result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "CORRENTES", $"Mesa superior travada pelas correntes das ligações em {string.Join("; ", sag.Select(x => x.ToString("0.###", CultureInfo.InvariantCulture)))} m da peça: K·L do eixo fraco e L_b na gravidade entre elas; na sucção a mesa de baixo continua destravada.")).ToList() };
            // Tubo certificado por edição antiga da A500 pode ter f_y menor no circular (290 e 315 MPa na A500-07).
            if (SteelGrades.Of(member.Material) is { Standard: "ASTM A500" } a500 && result.Checks.Count > 0)
                result = result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "ACO_A500_EDICAO_2023", $"{a500.Name}: f_y = {a500.Fy / 1000:0} MPa e f_u = {a500.Fu / 1000:0} MPa, mínimos da ASTM A500/A500M-23 (Tabela 2). Confira o certificado: edições antigas davam f_y menor no tubo circular.")).ToList() };
            result = FilledTube(model, member, result, forces, ultimate, piece?.Length ?? member.Length,
                only => CheckMember(member, model.EffectiveDesign(member), model.EffectiveDesignOptions(member), only, ultimate, piece, net, null));
            result = WithTorsion(member, result, slack ? new TensionOnlyForces(forces) : forces, ultimate, piece?.Length ?? member.Length);
            if (result.Code is null || result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error))
                return result;
            // Viga mista: a flecha com o perfil sozinho vezes I_a/I_ef,ℓ (L.5.2.2), a favor da segurança com o I_ef de
            // longa duração para a combinação inteira, porque as combinações de serviço não separam as parcelas.
            var ief = result.Checks.FirstOrDefault(c => c.Id == "nbr8800.mista")?.Trail?.Find("nbr8800.mista.ief");
            var mixedScale = ief?.Symbols?.FirstOrDefault(s => s.Name == "I_a") is { } ia && ief.Symbols.FirstOrDefault(s => s.Name == "I_ef,ℓ") is { Value: > 0 } il
                ? (Factor: ia.Value / il.Value, Ia: ia.Value, Ief: il.Value) : ((double Factor, double Ia, double Ief)?)null;
            var deflection = Deflection(model, member, forces, piece, mixedScale).ToList();
            deflection.AddRange(ColumnDrift.Check(model, member, forces, columns.Value, cranes.Value));
            if (mixedScale is not null && deflection.Count > 0 && result.Checks.Any(c => c.Id == "nbr8800.mista"))
                result = result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_MISTA_FLECHA", "Viga mista: flecha com a inércia efetiva de longa duração, I_ef,ℓ, em toda a combinação de serviço, a favor da segurança na viga escorada. Na não escorada, a flecha do peso próprio e do concreto fresco é a do perfil sozinho, conferida à parte.", Nbr8800.Ref("L.5.2"))).ToList() };
            // Não escorada (L.5.2.3): o peso próprio e o concreto fresco fletem o perfil sozinho, e não a seção mista. Sem a
            // contraflecha no critério, a soma acima do limite é pendência com o valor dela, e não reprovação.
            if (mixedScale is { } ms && deflection.FirstOrDefault(c => c.Id == "nbr8800.flecha.total")?.Trail is { } total
                && result.Checks.FirstOrDefault(c => c.Id == "nbr8800.mista.construcao")?.Trail.Symbols.FirstOrDefault(s => s.Name == "δ_c") is { } fresh
                && total.Symbols.FirstOrDefault(s => s.Name == "δ_lim") is { } allowed
                && Math.Abs(total.Value) + fresh.Value * (1 - ms.Factor) is var sum)
            {
                // Contraflecha do concreto fresco gravada no critério: δ_0 da Tabela B.1, descontada da soma.
                // Só o que falta para o limite, ao milímetro para cima, e nunca acima de δ_c (ao milímetro para baixo).
                var camber = model.EffectiveDesignOptions(member).TryGetValue(CompositeBeamKeys.CamberFresh, out var cf) && bool.TryParse(cf, out var on) && on && sum > allowed.Value
                    ? Math.Min(Math.Ceiling((sum - allowed.Value) * 1000 - 1e-6), Math.Floor(fresh.Value * 1000 + 1e-9)) / 1000 : 0;
                if (camber > 0)
                    result = result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_MISTA_CONTRAFLECHA_ADOTADA", $"Viga mista não escorada com contraflecha de {camber * 1000:0} mm (o que falta para o limite, até a flecha do peso próprio e do concreto fresco no perfil sozinho, {fresh.Value * 1000:0.#} mm): especifique na fabricação. Flecha total descontada: {(sum - camber) * 1000:0.#} mm, limite {allowed.Value * 1000:0.#} mm.", Nbr8800.Ref("L.5.2.3"))).ToList() };
                if (sum - camber > allowed.Value)
                    result = result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, PendingChecks.UnshoredCamber, $"Viga mista não escorada: com o peso próprio e o concreto fresco no perfil sozinho ({fresh.Value * 1000:0.#} mm), a flecha total chega a {sum * 1000:0.#} mm, acima do limite de {allowed.Value * 1000:0.#} mm. Preveja contraflecha de pelo menos {Math.Ceiling((sum - camber - allowed.Value) * 1000 - 1e-6):0} mm, ou escore a viga na concretagem e marque isso no critério (ou marque a contraflecha do concreto fresco).", Nbr8800.Ref("L.5.2.3"))).ToList() };
            }
            var notes = result.Notes.Concat(PendingChecks.ActiveDeflectionNote(model, member)).ToList();
            // Sem combinação de serviço a flecha também some: a nota diz o motivo em vez de calar (achado da frente IA).
            // Contravento, tirante e pilar não têm flecha na Tabela B.1 (o pilar tem o deslocamento lateral, ColumnDrift): a nota
            // neles só poluía a lista (centenas no galpão treliçado de teste, 25/12).
            if (deflection.Count == 0 && model.EffectiveDesign(member).Role is not (MemberRole.Brace or MemberRole.Tie or MemberRole.Column))
                // Sem nenhuma combinação de serviço é pendência (SEM_SERVICO, como no concreto), não "atende" com nota.
                notes.Add(forces.Combinations.Any(c => !c.Ultimate) ? new(CriteriaIssueKind.Note, "FLECHA_NAO_VERIFICADA",
                    "Flecha não verificada: sem limite de flecha nos critérios da barra (a Tabela B.1 sugere L/350 em vigas de piso e L/250 em terças) ou sem a flecha da combinação de serviço.", Nbr8800.Ref("Anexo B")) : new(CriteriaIssueKind.Note, "SEM_SERVICO", "Flecha não verificada: não há combinação de serviço (ELS) no cálculo. Gere as combinações de serviço da NBR 8681 em Carregamentos > Combinações, ou escreva combinações à mão com nome começando por \"ELS\".", Nbr8800.Ref("Anexo B")));
            // Laje (placa) apoiada na viga sem o travamento declarado: não se supõe que ela trave a mesa, porque isso pede
            // conectores ou ligação efetiva, e só vale para a mesa em contato; a nota diz onde declarar (L_b da mesa superior).
            if (result.Code == SteelDesignCode.Nbr8800 && model.EffectiveDesign(member).LateralBuckling?.Top is null
                && !result.Checks.Any(c => c.Id == "nbr8800.mista") && SlabOn(model, member) is { } slab)
                notes.Add(new(CriteriaIssueKind.Note, "LAJE_SEM_TRAVAMENTO", $"A laje \"{slab.Name ?? $"placa {slab.Id}"}\" se apoia nesta barra, mas o travamento da mesa superior por ela não foi considerado. Com conectores ou ligação efetiva, declare o travamento da mesa superior (L_b ou posições) nos critérios; ele vale só para a mesa em contato com a laje.", Nbr8800.Ref("5.4.2")));
            var local = new List<MemberCheck>();
            var spanChecked = false;
            if (result.Code == SteelDesignCode.Nbr8800 && Profile(member.Section) is var (shapeOf, _)
                && shapeOf.Shape is ProfileShape.ParallelFlangeI or ProfileShape.MonosymmetricI or ProfileShape.TaperedFlangeI or ProfileShape.TaperedFlangeChannel)
            {
                // Forças localizadas (5.7) nos nós das pontas e no vão: o I simples em pé. No U e no I monossimétrico a mesma
                // busca só diz se alguma mesa recebe força: sem nenhuma, não há o que verificar nem pendência.
                var verified = shapeOf.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI;
                var reached = true;
                if (member.Section.AxisOnLocalY != SectionAxis.Y && SteelGrades.Of(member.Material) is { } grade && (LocalI(member.Section) ?? Silhouette(member.Section)) is { } li)
                {
                    var bearing = model.EffectiveDesignOptions(member).TryGetValue(ColdFormedKeys.BearingLength, out var bl)
                        && double.TryParse(bl, NumberStyles.Float, CultureInfo.InvariantCulture, out var bv) && bv > 0 ? bv : 0;
                    var (lc, ln) = LocalForcesAtNodes.Check(model, member, li, new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus),
                        slack ? new TensionOnlyForces(forces) : forces, ultimate, bearing, LocalI);
                    reached = lc.Count > 0 || ln.Count > 0;
                    if (verified)
                    {
                        local.AddRange(lc);
                        notes.AddRange(ln);
                    }

                    if (LocalForcesAtNodes.InSpan(model, member, li, new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus), forces, ultimate) is var (sc, sn))
                    {
                        reached |= sc.Count > 0;
                        if (verified)
                        {
                            local.AddRange(sc);
                            notes.AddRange(sn);
                        }

                        spanChecked = true;
                    }
                }

                if (!spanChecked && model.LoadCases.Any(lc => lc.PointLoads.Any(l => l.Member.Id == member.Id)))
                    notes.Add(new(CriteriaIssueKind.Note, PendingChecks.LocalForcesUnchecked, "Forças localizadas na alma e na mesa (5.7) das cargas concentradas no meio da barra não verificadas: a barra verifica só as dos nós das pontas (apoio, pilar, terça, joelho).", Nbr8800.Ref("5.7")));
                else if (reached && !(verified && member.Section.AxisOnLocalY != SectionAxis.Y && member.Section.Profile?.Arrangement is null))
                    notes.Add(new(CriteriaIssueKind.Note, PendingChecks.LocalForcesUnchecked, "Forças localizadas na alma e na mesa (5.7) não verificadas neste perfil: confira nos apoios sobre a mesa e sob cargas concentradas, ou use enrijecedores.", Nbr8800.Ref("5.7")));
            }

            if (Profile(member.Section) is var (shearCenterProfile, _) && SteelGrades.Of(member.Material) is { } scGrade
                && ShearCenterLoad.Note(model, member, shearCenterProfile, new CodeSteel(scGrade.Fy, scGrade.Fu, scGrade.ElasticModulus, scGrade.ShearModulus), result.Code == SteelDesignCode.Nbr14762) is { } shearCenter)
                notes.Add(shearCenter);

            // As notas genéricas de fadiga e vibração só nas vigas de alma cheia (perfil I): em banzo de treliça, tubo de torre ou
            // cantoneira elas apareciam às centenas sem dizer nada (varredura dos modelos de teste, 25/12).
            var floorBeam = Profile(member.Section) is var (shapeOfBeam, _) && member.Section.Profile?.Arrangement is null
                && shapeOfBeam.Shape is ProfileShape.ParallelFlangeI or ProfileShape.MonosymmetricI or ProfileShape.TaperedFlangeI;
            var fatigue = result.Code == SteelDesignCode.Nbr8800 ? Fatigue(model, member, forces, piece?.Length ?? member.Length) : null;
            if (fatigue is not null)
                deflection.Add(fatigue);
            // Barra carregada pelas posições de uma ponte (grupo de casos alternativos com cargas concentradas nela): a fadiga
            // é obrigatória e, sem as chaves fatigue.*, fica como pendência (achado da Interface B).
            else if (result.Code == SteelDesignCode.Nbr8800 && model.LoadGroups.Any(g => CranePositions(g, member)))
                notes.Add(new(CriteriaIssueKind.Note, "FADIGA_PONTE_NAO_VERIFICADA", "Fadiga não verificada numa barra carregada pelas posições de uma ponte: informe a categoria do detalhe e os ciclos na aba Norma do tipo de barra (fatigue.category e fatigue.cycles).", Nbr8800.Ref("Anexo H")));
            // Fadiga sem ponte nem chaves fatigue.*: a nota genérica saía em todas as vigas de prédio e de cobertura, onde as
            // ações variáveis não se repetem a ponto de pedir o Anexo H; apoio de máquina fica com as chaves no critério.
            // Vibração de piso só em viga horizontal: viga inclinada é de cobertura.
            if (model.EffectiveDesign(member).Role == MemberRole.Beam && result.Code == SteelDesignCode.Nbr8800 && floorBeam
                && Math.Abs(member.EndPoint.Z - member.StartPoint.Z) <= 0.02 * member.Length)
            {
                var (vibration, why) = Vibration(model, loaded, member, model.EffectiveDesignOptions(member), piece?.Length ?? member.Length);
                if (vibration is not null)
                    deflection.Add(new MemberCheck("nbr8800.vibracao", vibration.Title, vibration.Norm!, "frequente", (piece?.Length ?? member.Length) / 2, vibration.Verdict!.Utilization, vibration));
                else if (why.Length > 0)
                    notes.Add(new(CriteriaIssueKind.Note, "VIBRACAO_NAO_VERIFICADA", $"Vibração do piso não verificada: {why}", Nbr8800.Ref("Anexo I")));
            }
            return result with { Checks = result.Checks.Concat(local).Concat(deflection).ToList(), Notes = notes };
        }
    }

    /// <summary>
    /// Fator da rigidez à flexão no eixo forte da viga mista para a análise: I_ef/I_a, com I_ef da seção mista para
    /// cargas de curta duração (NBR 8800:2024, L.5.2.2.1) e I_a do perfil. Nulo quando a barra não é viga mista
    /// que a fachada verifica (critério sem <c>composite.*</c>, perfil que não é I ou H em pé, aço fora do catálogo,
    /// critério inválido): a análise fica com a rigidez do perfil.
    /// </summary>
    public static double? CompositeBendingFactor(StructuralModel model, Member m)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(m);
        try
        {
            if (CompositeBeamCriteria.FromOptions(model.EffectiveDesignOptions(m)) is not { } mc || !m.IsPrismatic
                || m.Section.AxisOnLocalY == SectionAxis.Y || SteelGrades.Of(m.Material) is not { } grade
                || Profile(m.Section) is not var (profile, family) || CompositeOf(m.Section, profile, family) is not null
                || profile.Shape != ProfileShape.ParallelFlangeI || profile.Section is not CatalogI ci)
                return null;
            var p = profile.Properties;
            var steelI = new ISection(ci.D, ci.Bf, ci.Tf, ci.Tw, ci.D - 2 * ci.Tf - 2 * ci.R, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, family.Fabrication == Fabrication.Welded);
            var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
            var beam = new CompositeBeam(steelI, steel, mc.Slab, m.Length, mc.BeamSpacing / 2, mc.BeamSpacing / 2, mc.Stud, mc.StudCount, mc.Shored);
            var factor = Nbr8800CompositeBeam.Resistance(beam).EffectiveInertia / p.Ix;
            return factor > 1 ? factor : null;
        }
        catch (Exception e) when (e is FormatException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Pilar misto de tubo preenchido (Anexo M) quando o critério traz o f_ck do enchimento: a compressão e a interação
    /// do tubo de aço dão lugar às da seção mista (modelo de cálculo I); cortante e torção ficam no tubo (M.5.1.2-a).
    /// </summary>
    /// <summary>Laje (placa Slab) no plano das duas pontas da barra, com o meio da barra dentro ou na borda do contorno.</summary>
    private static Plate? SlabOn(StructuralModel model, Member m)
    {
        var (a, b) = (new Vector3(m.Start.X, m.Start.Y, m.Start.Z), new Vector3(m.End.X, m.End.Y, m.End.Z));
        var mid = new Vector3((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
        foreach (var plate in model.Plates.Where(q => q.Kind == PlateKind.Slab && q.Outline.Count >= 3))
        {
            // Normal de Newell; a barra conta quando as pontas estão no plano da placa (5 cm de folga).
            var o = plate.Outline;
            double nx = 0, ny = 0, nz = 0;
            for (var i = 0; i < o.Count; i++)
            {
                var (p, q) = (o[i], o[(i + 1) % o.Count]);
                nx += (p.Y - q.Y) * (p.Z + q.Z);
                ny += (p.Z - q.Z) * (p.X + q.X);
                nz += (p.X - q.X) * (p.Y + q.Y);
            }
            var n = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (n < 1e-12)
                continue;
            double Off(Vector3 v) => Math.Abs((v.X - o[0].X) * nx + (v.Y - o[0].Y) * ny + (v.Z - o[0].Z) * nz) / n;
            if (Off(a) > 0.05 || Off(b) > 0.05)
                continue;
            // Projeta no plano coordenado mais próximo do da placa e testa o meio da barra (dentro ou a 5 cm da borda).
            Func<Vector3, (double U, double V)> uv = Math.Abs(nz) >= Math.Abs(nx) && Math.Abs(nz) >= Math.Abs(ny) ? v => (v.X, v.Y)
                : Math.Abs(ny) >= Math.Abs(nx) ? v => (v.Z, v.X) : v => (v.Y, v.Z);
            var pt = uv(mid);
            var poly = o.Select(uv).ToList();
            var inside = false;
            var near = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var (pi, pj) = (poly[i], poly[j]);
                if ((pi.V > pt.V) != (pj.V > pt.V) && pt.U < (pj.U - pi.U) * (pt.V - pi.V) / (pj.V - pi.V) + pi.U)
                    inside = !inside;
                var (du, dv) = (pj.U - pi.U, pj.V - pi.V);
                var t = Math.Clamp(((pt.U - pi.U) * du + (pt.V - pi.V) * dv) / Math.Max(du * du + dv * dv, 1e-18), 0, 1);
                near |= Math.Sqrt(Math.Pow(pi.U + t * du - pt.U, 2) + Math.Pow(pi.V + t * dv - pt.V, 2)) < 0.05;
            }
            if (inside || near)
                return plate;
        }
        return null;
    }

    private static MemberCheckResult FilledTube(StructuralModel model, Member m, MemberCheckResult result, IDesignForces forces, IReadOnlyList<string> combinations, double length,
        Func<IDesignForces, MemberCheckResult>? steelOnly = null)
    {
        var options = model.EffectiveDesignOptions(m);
        if (result.Code != SteelDesignCode.Nbr8800 || result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error)
            || !options.TryGetValue(CompositeColumnKeys.Fck, out var text) || string.IsNullOrWhiteSpace(text))
            return result;
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fck) || fck <= 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "CRITERIO_INVALIDO", $"\"{CompositeColumnKeys.Fck}\" deve ser um número positivo (MPa), não \"{text}\".");
        if (Profile(m.Section) is not var (profile, _) || SteelGrades.Of(m.Material) is not { } grade || m.Section.Profile?.Arrangement is not null
            || profile.Section is not (CircularTubeSection or RectangularTubeSection or CatalogI) || profile.Section is CatalogI && profile.Shape != ProfileShape.ParallelFlangeI)
            return result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "PILAR_MISTO_SO_TUBO", "Pilar misto só com tubo de aço preenchido ou perfil I revestido, isolados: a barra foi verificada como aço só.", Nbr8800.Ref("Anexo M"))).ToList() };
        var p = profile.Properties;
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y;
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(fck);
        var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
        Func<double, double, double, double, double, CalcStep> interaction;
        string kind;
        if (profile.Section is CatalogI ci)
        {
            // I revestido: b_c, h_c, Ø e cobrimento das 4 barras de canto vêm do critério, em mm.
            double? Mm(string key) => options.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && x > 0 ? x / 1000 : null;
            if (Mm(CompositeColumnKeys.Width) is not { } bc || Mm(CompositeColumnKeys.Height) is not { } hc || Mm(CompositeColumnKeys.BarDiameter) is not { } bar || Mm(CompositeColumnKeys.BarCover) is not { } cover)
                return Refuse(m, SteelDesignCode.Nbr8800, "CRITERIO_INVALIDO", $"Perfil I revestido: informe b_c, h_c, diâmetro e cobrimento das barras (mm) em \"{CompositeColumnKeys.Width}\", \"{CompositeColumnKeys.Height}\", \"{CompositeColumnKeys.BarDiameter}\" e \"{CompositeColumnKeys.BarCover}\".");
            var ca50 = Reacao.Catalogs.Materials.ReinforcingSteels.CA50;
            var (ex, ey, ab) = (bc / 2 - cover, hc / 2 - cover, Math.PI * bar * bar / 4);
            var encased = new EncasedI(ci.D, ci.Bf, ci.Tf, ci.Tw, p.Area, p.Ix, p.Iy, p.Zx, p.Zy, hc, bc,
                [new(ex, ey, ab), new(-ex, ey, ab), new(ex, -ey, ab), new(-ex, -ey, ab)], concrete.Fck, concrete.SecantModulus, ca50.Fyk, ca50.ElasticModulus);
            interaction = (lx, ly, n, mx, my) => Nbr8800CompositeColumn.Interaction(encased, steel, lx, ly, n, mx, my);
            kind = $"perfil I revestido com concreto de f_ck = {fck:0.#} MPa ({bc * 1000:0} x {hc * 1000:0} mm, 4 Ø {bar * 1000:0.#} mm CA-50 nos cantos)";
        }
        else
        {
            var tube = profile.Section switch
            {
                CircularTubeSection c => new FilledTube(true, c.D, c.D, c.T, 0, p.Area, p.Ix, p.Iy, p.Zx, p.Zy, concrete.Fck, concrete.SecantModulus),
                RectangularTubeSection r => new FilledTube(false, r.H, r.B, r.T, r.R, p.Area, p.Ix, p.Iy, p.Zx, p.Zy, concrete.Fck, concrete.SecantModulus),
                _ => throw new InvalidOperationException(),
            };
            interaction = (lx, ly, n, mx, my) => Nbr8800CompositeColumn.Interaction(tube, steel, lx, ly, n, mx, my);
            kind = $"tubo preenchido com concreto de f_ck = {fck:0.#} MPa, sem armadura,";
        }

        var design = model.EffectiveDesign(m);
        var lx = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length);
        var ly = BucklingLengths.WeakAxis(design, length);
        var all = combinations.SelectMany(c => forces.Stations(m.Id, c).Select(f => (C: c, F: f))).Where(t => t.F.N < 0).ToList();
        var kept = result.Checks.Where(c => c.Id is not ("nbr8800.compressao" or "nbr8800.interacao") && !c.Id.StartsWith("nbr8800.flexao", StringComparison.Ordinal)).ToList();
        try
        {
            CalcStep? worst = null;
            (string C, SectionForces F) at = (string.Empty, default!);
            foreach (var t in all)
            {
                var (mx, my) = lying ? (t.F.Mz, t.F.My) : (t.F.My, t.F.Mz);
                var step = interaction(lx, ly, -t.F.N, mx, my);
                if (worst is null || step.Verdict!.Utilization > worst.Verdict!.Utilization)
                    (worst, at) = (step, t);
            }

            if (worst is null)
                return result with { Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "PILAR_MISTO_SEM_COMPRESSAO", "Pilar misto sem compressão nas combinações: verificado como aço só.", Nbr8800.Ref("Anexo M"))).ToList() };
            var axial = worst.Find("nbr8800.pilarmisto.compressao")!;
            axial.Verdict = new TrailVerdict(-at.F.N <= axial.Value, -at.F.N / axial.Value);
            kept.Add(new MemberCheck("nbr8800.pilarmisto.compressao", axial.Title, axial.Norm!, at.C, at.F.X, axial.Verdict.Utilization, axial) { Forces = at.F });
            kept.Add(new MemberCheck("nbr8800.pilarmisto.interacao", worst.Title, worst.Norm!, at.C, at.F.X, worst.Verdict!.Utilization, worst) { Forces = at.F });
        }
        catch (NotSupportedException e)
        {
            return Refuse(m, SteelDesignCode.Nbr8800, "PILAR_MISTO_FORA", $"Pilar misto \"{profile.Designation}\": {e.Message}");
        }

        // Seções sem compressão (sucção do vento, tração): o Anexo M não as cobre, e a flexão e a interação do aço saíam
        // junto com as de compressão, deixando o momento dessas seções sem verificação. Elas voltam pelo perfil de aço só
        // (concreto desprezado, a favor da segurança).
        var loose = combinations.SelectMany(c => forces.Stations(m.Id, c)).Any(f => f.N >= 0 && Math.Abs(f.My) + Math.Abs(f.Mz) > 1e-6);
        if (loose && steelOnly?.Invoke(new NonCompressionForces(forces)) is { } bare)
            kept.AddRange(bare.Checks.Where(c => c.Id == "nbr8800.interacao" || c.Id.StartsWith("nbr8800.flexao", StringComparison.Ordinal)));
        var note = new CriteriaIssue(CriteriaIssueKind.Note, "PILAR_MISTO", $"Pilar misto de {kind} pelo modelo de cálculo I; a introdução de cargas (M.2) e a fase antes do concreto endurecer (M.1.3-i) ficam com o usuário.", Nbr8800.Ref("Anexo M"));
        return result with { Checks = kept, Notes = result.Notes.Append(note).ToList() };
    }

    /// <summary>
    /// Momento de torção até 1 N·m (kN·m) é ruído numérico do modelo 3D (terça presa nas duas pontas sem liberar a torção),
    /// não esforço de projeto; com 1e-6 qualquer formado a frio de pórtico 3D ficava sem verificação (achado do Catálogo).
    /// </summary>
    private const double TorqueNoise = 1e-3;

    /// <summary>Fração da tensão de cisalhamento resistente até a qual a torção do formado a frio é desprezada.</summary>
    private const double NegligibleTorsion = 0.10;

    /// <summary>Dois U formados a frio iguais, em I ou em caixão: cada um leva metade dos esforços.</summary>
    private static bool TwinChannels(Section section) =>
        section.Profile is { Arrangement: nameof(CompositeArrangement.DoubleI) or nameof(CompositeArrangement.DoubleBox) } r
        && (r.Second is null || r.Second == r.Designation)
        && Profile(section) is ({ Section: Reacao.Catalogs.Sections.ColdFormedChannelSection or Reacao.Catalogs.Sections.ColdFormedLippedChannelSection }, _);

    private static int Pieces(Section section) => TwinChannels(section) ? 2 : 1;

    /// <summary>As seções da barra em todas as combinações, na ordem delas.</summary>
    private static List<(string Combination, SectionForces F)> StationsOf(IDesignForces forces, int memberId, IReadOnlyList<string> combinations)
    {
        // O tamanho sai da primeira combinação: com milhares delas, a lista crescendo copiava megabytes por barra.
        var all = new List<(string, SectionForces)>(combinations.Count == 0 ? 0 : combinations.Count * forces.Stations(memberId, combinations[0]).Count);
        foreach (var c in combinations)
            foreach (var f in forces.Stations(memberId, c))
                all.Add((c, f));
        return all;
    }

    /// <summary>
    /// Torção (5.5.2): sem ela a barra saía "atende" com qualquer T. Tubos pelo momento resistente de 5.5.2.1 e a
    /// interação de 5.5.2.2 (com os aproveitamentos já calculados, a favor da segurança); perfis abertos laminados por
    /// tensões (5.5.2.3), com τ de Saint-Venant na chapa mais grossa, τ = T·t_máx/J, somado ao da força cortante, e
    /// σ = |N|/A + |M_x|/W_x + |M_y|/W_y + σ_w. Compostas com as peças trabalhando juntas pela seção de parede fina única
    /// (Bredt nas células, área setorial nas abertas); com presilhas, pela soma das peças. O resto (NBR 14762, seções sem
    /// espessura conhecida) volta não verificado, com o motivo.
    /// </summary>
    private static MemberCheckResult WithTorsion(Member m, MemberCheckResult result, IDesignForces forces, IReadOnlyList<string> combinations, double length)
    {
        if (result.Code is null || result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error))
            return result;
        var all = StationsOf(forces, m.Id, combinations);
        if (all.Count == 0 || all.Max(t => Math.Abs(t.F.T)) <= TorqueNoise)
            return result;
        var peak = all.MaxBy(t => Math.Abs(t.F.T));
        MemberCheckResult Unchecked(string why) => result with
        {
            Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Error, "TORCAO_NAO_VERIFICADA",
                $"Momento de torção de {Math.Abs(peak.F.T):0.###} kN·m na barra: {why}")).ToList(),
        };
        MemberCheckResult With(string id, string title, (string C, SectionForces F) at, CalcStep trail, CriteriaIssue? note = null) => result with
        {
            Checks = result.Checks.Append(new MemberCheck(id, title, trail.Norm!, at.C, at.F.X, trail.Verdict?.Utilization ?? 0, trail) { Forces = at.F }).ToList(),
            Notes = note is null ? result.Notes : result.Notes.Append(note).ToList(),
        };
        if (result.Code != SteelDesignCode.Nbr8800 && Profile(m.Section) is ({ Section: Reacao.Catalogs.Sections.ColdFormedSectionBase cf } single, _)
            && SteelGrades.Of(m.Material) is { } coldGrade && single.Properties.J > 0)
        {
            // Torção residual do modelo 3D: com τ até 10% da resistente, √(1 − 0,1²) tira 0,5% da resistência às tensões
            // normais, e a barra segue verificada com a nota. Acima disso continua sem verificação.
            var tau = Math.Abs(peak.F.T) / Pieces(m.Section) * cf.T / single.Properties.J;
            var share = tau / (0.6 * coldGrade.Fy / Nbr8800.GammaA1);
            if (share <= NegligibleTorsion)
                return result with
                {
                    Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_DESPREZADA",
                        $"Momento de torção de {Math.Abs(peak.F.T):0.####} kN·m desprezado: τ = T·t/J = {tau / 1000:0.#} MPa, {share:P0} de 0,6·f_y/γ_a1 (até {NegligibleTorsion:P0}). O empenamento não foi calculado.")).ToList(),
                };
        }

        if (result.Code != SteelDesignCode.Nbr8800)
            return Unchecked("a NBR 14762 não traz verificação de torção. Verifique à parte ou tire a torção do modelo (liberação na ponta).");
        if (Profile(m.Section) is not var (profile, _) || SteelGrades.Of(m.Material) is not { } grade)
            return Unchecked("seção ou aço sem dados para a torção.");
        var composite = m.Section.Profile is { Arrangement: not null };
        // Peças que trabalham juntas: τ e ω_n da seção montada, e não da peça (na célula fechada T·t/J dava uma fração da τ de Bredt).
        var built = composite && CompositeSection.From(m.Section.Profile, d => ProfileCatalogs.WithUser.SelectMany(c => c.Profiles).FirstOrDefault(x => x.Designation == d)) is { ShearPerTorque: > 0 } whole ? whole : null;
        if (composite && (built is null && m.Section.Profile!.Second is { } second && second != m.Section.Profile.Designation || m.Section.Profile!.Arrangement == nameof(CompositeArrangement.CompositeSlab)
            || m.Section.Bounds is null || !(m.Section.TorsionConstant > 0)))
            return Unchecked("a fachada só verifica torção em compostas de peças iguais com a seção completa gravada.");
        var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
        var p = profile.Properties;
        double U(Func<MemberCheck, bool> pick) => result.Checks.Where(pick).Select(c => c.Utilization).DefaultIfEmpty(0).Max();
        CalcStep? tube = composite ? null : profile.Section switch
        {
            CircularTubeSection c => Nbr8800Torsion.CircularTube(c.D, c.T, length, steel, Math.Abs(peak.F.T)),
            RectangularTubeSection r => Nbr8800Torsion.RectangularTube(r.B, r.H, r.T, steel, torque: Math.Abs(peak.F.T)),
            _ => null,
        };
        if (tube is not null)
        {
            var ut = tube.Verdict!.Utilization;
            if (ut > 0.20)
            {
                // (N/N_Rd + M/M_Rd) + (V/V_Rd + T/T_Rd)², com os maiores aproveitamentos da barra (envoltória).
                var un = U(c => c.Id is "nbr8800.compressao" or "nbr8800.tracao");
                var um = U(c => c.Id.StartsWith("nbr8800.flexao", StringComparison.Ordinal));
                var uv = U(c => c.Id.StartsWith("nbr8800.cortante", StringComparison.Ordinal));
                var value = un + um + Math.Pow(uv + ut, 2);
                tube.Add(new CalcStep
                {
                    Id = "nbr8800.torcao.interacao",
                    Title = "Interação com a torção",
                    Formula = "(N_Sd/N_Rd + M_Sd/M_Rd) + (V_Sd/V_Rd + T_Sd/T_Rd)² ≤ 1,0",
                    Symbols = [new("N_Sd/N_Rd", un, "", "maior da barra"), new("M_Sd/M_Rd", um, "", "maior da barra"), new("V_Sd/V_Rd", uv, "", "maior da barra"), new("T_Sd/T_Rd", ut, "", "torção")],
                    Value = value,
                    Norm = Nbr8800.Ref("5.5.2.2"),
                    Comment = "Aproveitamentos tomados nos piores pontos de cada esforço, a favor da segurança.",
                });
                tube.Verdict = new TrailVerdict(value <= 1, Math.Max(ut, value));
            }

            return With("nbr8800.torcao", "Torção", peak, tube);
        }

        double? tmax = profile.Section switch
        {
            CatalogI i => Math.Max(i.Tf, i.Tw),
            TaperedISection ti => Math.Max(ti.Tf, ti.Tw),
            MonosymmetricISection mi => Math.Max(Math.Max(mi.Tfs, mi.Tfi), mi.Tw),
            TaperedChannelSection u => Math.Max(u.Tf, u.Tw),
            CatalogTee t => Math.Max(t.Tf, t.Tw),
            AngleSection a => a.T,
            // Retângulo cheio: τ_máx = T/(α·b·t²) (Roark); T·t/J com J = β·b·t³ dá τ ≥ esse, pois β ≤ α (igual na chapa fina).
            RectangleSection r when profile.Shape == ProfileShape.FlatBar => Math.Min(r.B, r.H),
            _ => null,
        };
        // Composta aberta (dupla cantoneira, 2U, platabandas...): Saint-Venant com J, A e módulos da seção composta gravada
        // (J das peças somadas, mais as ligações contínuas), t_máx da peça; achado da frente Testes com banzos de treliça.
        var b = m.Section.Bounds;
        var (j, area, wx, wy) = composite
            ? (m.Section.TorsionConstant, m.Section.Area, m.Section.InertiaY / Math.Max(-b!.ZMin, b.ZMax), m.Section.InertiaZ / Math.Max(-b.YMin, b.YMax))
            : (p.J, p.Area, p.Wx, p.Wy);
        if (built is not null)
            tmax = built.ShearPerTorque * j;
        if (tmax is not { } tm || !(j > 0) || !(wx > 0) || !(wy > 0))
            return Unchecked("a fachada não tem a espessura das chapas desta seção para a tensão de torção.");
        // No I duplamente simétrico e no U, o empenamento aparece mesmo com as pontas livres quando o torque varia no vão. Sem o
        // bimomento, vale o limite superior B ≤ T_máx/λ (barra longa com torque concentrado): σ_w = T_máx·W_n/(λ·C_w), com
        // λ = √(G·J/(E·C_w)) e W_n = h_o·b_f/4 (Vlasov; conferido contra cascas no OpenSees, ADR 0054). No U, W_n é o maior entre
        // a ponta da mesa, h_o·(b − e)/2, e o canto com a alma, h_o·e/2 (Seaburg e Carter, AISC Design Guide 9, apêndice C).
        var tmaxBy = new Dictionary<string, double>();
        foreach (var (c, f) in all)
            tmaxBy[c] = Math.Max(tmaxBy.GetValueOrDefault(c), Math.Abs(f.T));
        // IPN pela espessura média da mesa, como nas tabelas dos fabricantes.
        double? normalized = profile.Section switch
        {
            CatalogI wi => (wi.D - wi.Tf) * wi.Bf / 4,
            TaperedISection ti => (ti.D - ti.Tf) * ti.Bf / 4,
            // Monossimétrico: a ponta da mesa mais longe do centro de cisalhamento, que fica mais perto da mesa de maior inércia.
            MonosymmetricISection mi when mi.Tfs * Math.Pow(mi.Bfs, 3) is var ms && mi.Tfi * Math.Pow(mi.Bfi, 3) is var mb =>
                (mi.D - (mi.Tfs + mi.Tfi) / 2) / (2 * (ms + mb)) * Math.Max(mb * mi.Bfs, ms * mi.Bfi),
            TaperedChannelSection u when u.Bf - u.Tw / 2 is var ub && u.D - u.Tf is var uh => uh / 2 * (3 * ub * ub * u.Tf / (6 * ub * u.Tf + uh * u.Tw) is var ue ? Math.Max(ub - ue, ue) : 0),
            _ => null,
        };
        var cwOf = p.Cw;
        if (composite)
        {
            (normalized, cwOf) = (built?.WarpingOrdinate, built?.Properties.Cw);
            // Paredes que se cruzam quase num ponto (dupla cantoneira em T): C_w de arredondamento, e ω_n/√C_w não tende a zero.
            // O I mais esbelto dos catálogos fica perto de 0,01 neste quociente.
            if (cwOf < 1e-3 * (m.Section.InertiaY + m.Section.InertiaZ) * Math.Pow(Math.Max(b!.ZMax - b.ZMin, b.YMax - b.YMin), 2))
                cwOf = 0;
        }
        double warping(string c) => normalized is { } wn && cwOf is > 0 and var cw
            ? tmaxBy[c] * wn / (Math.Sqrt(steel.G * j / (steel.E * cw)) * cw)
            : 0;
        // τ da força cortante, somada à da torção (as duas correm na mesma parede): o aproveitamento do cortante da barra, na
        // proporção da cortante da estação. A primeira verificação de cortante é a de V_z, quando há V_z.
        var (vzMax, vyMax) = (all.Max(t => Math.Abs(t.F.Vz)), all.Max(t => Math.Abs(t.F.Vy)));
        var shears = result.Checks.Where(c => c.Id.StartsWith("nbr8800.cortante", StringComparison.Ordinal)).Select(c => c.Utilization).ToList();
        var uz = vzMax > 0 ? shears.FirstOrDefault() / vzMax : 0;
        var uy = vyMax > 0 ? shears.Skip(vzMax > 0 ? 1 : 0).FirstOrDefault() / vyMax : 0;
        double ShearStress(SectionForces f) => Math.Max(uz * Math.Abs(f.Vz), uy * Math.Abs(f.Vy)) * 0.6 * steel.Fy / Nbr8800.GammaA1;
        // A trilha é montada só para a pior seção.
        (double Sigma, double Tau) StressesAt((string C, SectionForces F) t) =>
            (Math.Abs(t.F.N) / area + Math.Abs(t.F.My) / wx + Math.Abs(t.F.Mz) / wy + warping(t.C), Math.Abs(t.F.T) * tm / j + ShearStress(t.F));
        double Ratio((string C, SectionForces F) t)
        {
            var (sigma, shear) = StressesAt(t);
            return Nbr8800Torsion.StressRatio(sigma, shear, steel);
        }

        // Viga mista: as tensões do perfil sozinho com o momento inteiro não valem (a laje leva a compressão). Interação pelos
        // aproveitamentos, como no tubo (5.5.2.2): (flexão da seção mista + σ_w/(f_y/γ_a1)) + (cortante + τ_T/τ_Rd)².
        if (result.Checks.Any(c => c.Id == "nbr8800.mista"))
        {
            var atPeak = peak;
            var (tauT, sigmaW) = (Math.Abs(atPeak.F.T) * tm / j, warping(atPeak.Combination));
            var (ut, uw) = (tauT / (0.6 * steel.Fy / Nbr8800.GammaA1), sigmaW / (steel.Fy / Nbr8800.GammaA1));
            var um = U(c => c.Id is "nbr8800.mista" || c.Id.StartsWith("nbr8800.flexao", StringComparison.Ordinal));
            var uv = U(c => c.Id.StartsWith("nbr8800.cortante", StringComparison.Ordinal));
            var value = um + uw + Math.Pow(uv + ut, 2);
            var step = new CalcStep
            {
                Id = "nbr8800.torcao.interacao",
                Title = "Interação com a torção (viga mista)",
                Formula = "(M_Sd/M_Rd + σ_w/(f_y/γ_a1)) + (V_Sd/V_Rd + τ_T/(0,6·f_y/γ_a1))² ≤ 1,0",
                Symbols = [new("M_Sd/M_Rd", um, "", "maior da barra, seção mista"), new("σ_w", sigmaW, "kN/m²", "empenamento, limite superior T_máx·W_n/(λ·C_w)"),
                    new("V_Sd/V_Rd", uv, "", "maior da barra"), new("τ_T", tauT, "kN/m²", "Saint-Venant, T·t_máx/J")],
                Value = value,
                Norm = Nbr8800.Ref("5.5.2.2"),
                Comment = "Aproveitamentos nos piores pontos de cada esforço, a favor da segurança; a flexão é a da viga mista, não a do perfil sozinho.",
                Verdict = new TrailVerdict(value <= 1, value),
            };
            return With("nbr8800.torcao", "Torção (viga mista)", (atPeak.Combination, atPeak.F), step);
        }

        (string C, SectionForces F) worstAt = all.MaxBy(Ratio);
        var governing = StressesAt(worstAt);
        var worst = (At: worstAt, Step: Nbr8800Torsion.Stresses(governing.Sigma, governing.Tau, steel), governing.Tau);
        var sw = warping(worst.At.C);
        var tauV = ShearStress(worst.At.F);
        worst.Step.Comment = (built is { IsClosed: true }
                ? $"τ_T = {(worst.Tau - tauV) / 1000:0.#} MPa (Bredt, fluxo da célula sobre a espessura da parede)"
                : $"τ_T = T·t_máx/J = {(worst.Tau - tauV) / 1000:0.#} MPa (Saint-Venant, t_máx = {tm * 1000:0.#} mm)")
            + $", mais τ_V = {tauV / 1000:0.#} MPa da força cortante; σ pela soma dos valores absolutos"
            + (sw > 0 ? $", com σ_w ≤ T_máx·W_n/(λ·C_w) = {sw / 1000:0.#} MPa do empenamento (limite superior)." : ".");
        return With("nbr8800.torcao", "Torção (tensões)", worst.At, worst.Step, sw > 0
            ? new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_EMPENAMENTO_LIMITE",
                "Torção de perfil aberto: τ de Saint-Venant e σ_w do empenamento por um limite superior (T_máx/λ), que sobra com torque distribuído; se reprovar, calcule o empenamento por Vlasov com o carregamento real.", Nbr8800.Ref("5.5.2.3"))
            // T, cantoneira (simples ou em par) e chapa têm C_w desprezível (as paredes de cada peça se cruzam num ponto): Saint-Venant basta. Nas demais
            // (peças ligadas por presilhas ou solda intermitente) o empenamento conta e fica por verificar: pendência, não "atende".
            : built is not null
                ? new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_SEM_EMPENAMENTO", built.IsClosed
                    ? "Torção por Bredt: na seção fechada o empenamento é desprezível."
                    : "Torção por Saint-Venant: nesta composta as paredes se cruzam quase num ponto e o empenamento é desprezível.", Nbr8800.Ref("5.5.2.3"))
            : profile.Section is CatalogTee or AngleSection || !composite && profile.Section is RectangleSection
                ? new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_SEM_EMPENAMENTO",
                    "Torção por Saint-Venant: neste perfil (T, cantoneira ou chapa) as paredes se cruzam num ponto e o empenamento é desprezível.", Nbr8800.Ref("5.5.2.3"))
                : new CriteriaIssue(CriteriaIssueKind.Note, PendingChecks.TorsionWarpingUnchecked,
                    "Torção só por Saint-Venant, com as peças separadas: as tensões normais de empenamento (que aparecem com a ponta impedida e também com as pontas livres quando o torque varia no vão) não entram e ficam por verificar. Use o empenamento por Vlasov à parte.", Nbr8800.Ref("5.5.2.3")));
    }

    /// <summary>
    /// Reação no apoio interno de barra contínua (NBR 14762, Anexo D, força interna): na ponta com momento que continua
    /// numa barra alinhada da mesma seção, a soma das cortantes dos dois lados na combinação; nula na ponta livre.
    /// </summary>
    private static Func<bool, string, double?> InteriorReaction(StructuralModel model, Member m, IDesignForces forces) => (atStart, combination) =>
    {
        var node = atStart ? m.Start : m.End;
        var mine = forces.Stations(m.Id, combination);
        if (mine.Count == 0)
            return null;
        var here = atStart ? mine[0] : mine[^1];
        if (Math.Abs(here.My) <= 0.05 * mine.Max(f => Math.Abs(f.My)) || Math.Abs(here.My) <= 1e-6)
            return null;
        var dir = (m.EndPoint - m.StartPoint).Normalized();
        var next = model.Members.FirstOrDefault(o => o.Id != m.Id && (o.Start.Id == node.Id || o.End.Id == node.Id) && o.Section.Name == m.Section.Name
            && Math.Abs(Vector3.Dot(dir, (o.EndPoint - o.StartPoint).Normalized())) > 0.999);
        if (next is null || forces.Stations(next.Id, combination) is not { Count: > 0 } theirs)
            return null;
        return Math.Abs(here.Vz) + Math.Abs((next.Start.Id == node.Id ? theirs[0] : theirs[^1]).Vz);
    };

    /// <summary>Só as seções sem compressão (N ≥ 0), para o pilar misto verificar pelo aço o que o Anexo M não cobre.</summary>
    private sealed class NonCompressionForces(IDesignForces inner) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            inner.Stations(memberId, combination).Where(f => f.N >= 0).ToList();

        public SectionForces? ForcesAt(int memberId, string combination, double x) => inner.ForcesAt(memberId, combination, x);
    }

    /// <summary>Esforços de barra só de tração, com o N negativo trocado por zero.</summary>
    private sealed class TensionOnlyForces(IDesignForces inner) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations => inner.Combinations;

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            inner.Stations(memberId, combination).Select(Clip).ToList();

        public double? Deflection(int memberId, string combination) => inner.Deflection(memberId, combination);

        public (double Z, double Y)? DeflectionLocal(int memberId, string combination) => inner.DeflectionLocal(memberId, combination);

        public double DeflectionSpanFactor(int memberId) => inner.DeflectionSpanFactor(memberId);

        public double CompositeStiffness(int memberId) => inner.CompositeStiffness(memberId);

        public (double X, double Y, double Z)? NodeDisplacement(int nodeId, string combination) => inner.NodeDisplacement(nodeId, combination);

        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => inner.CaseForcesAt(memberId, loadCase, x);

        public SectionForces? ForcesAt(int memberId, string combination, double x) =>
            inner.ForcesAt(memberId, combination, x) is { } f ? Clip(f) : null;

        private static SectionForces Clip(SectionForces f) => f.N < 0 ? f with { N = 0 } : f;
    }

    /// <summary>Aproveitamento à força axial abaixo do qual a barra não trabalha como comprimida ou tracionada.</summary>
    internal const double NegligibleAxial = 0.05;

    /// <summary>
    /// NBR 8800:2024, 5.2.8.1: o limite de 300 é recomendação para barras tracionadas (o responsável fixa outro por
    /// 5.2.8.3). Na viga sem nenhuma compressão e com tração abaixo de 5% da resistente (a força da ação de pórtico),
    /// a esbeltez sai das verificações e fica em nota com o L/r. Barra com compressão segue com o 200 de 5.3.7.1, e
    /// pilar, diagonal, terça e barra genérica seguem com os dois limites (decisão do João de 22/12: o 200 vale para
    /// barra comprimida, com travamento ou perfil resolvendo). Limite posto no critério continua reprovando.
    /// </summary>
    internal static MemberCheckResult NegligibleAxialSlenderness(MemberCheckResult result, MemberRole role)
    {
        if (role != MemberRole.Beam || result.Code != SteelDesignCode.Nbr8800 || result.Checks.FirstOrDefault(c => c.Id == "nbr8800.esbeltez") is not { Reference.Item: "5.2.8.1" } slender
            || result.Checks.Any(c => c.Id == "nbr8800.compressao"))
            return result;
        var axial = result.Checks.Where(c => c.Id == "nbr8800.tracao").ToList();
        if (axial.Count == 0 || axial.Max(c => c.Utilization) >= NegligibleAxial)
            return result;
        var ratio = slender.Trail.Value;
        return result with
        {
            Checks = result.Checks.Where(c => !ReferenceEquals(c, slender)).ToList(),
            Notes = result.Notes.Append(new CriteriaIssue(CriteriaIssueKind.Note, "ESBELTEZ_FORCA_AXIAL_DESPREZIVEL",
                $"L/r = {ratio:0.#} (recomendado até 300), mas a viga não tem compressão e a tração é desprezível (até {axial.Max(c => c.Utilization):P0} da resistente): a barra não trabalha tracionada e a recomendação não reprova. Para exigir o limite, informe-o no critério.",
                Nbr8800.Ref(slender.Reference.Item!))).ToList(),
        };
    }

    /// <summary>Limite de esbeltez do critério (5.2.8.3 e 5.3.7.2); vazio, inválido ou não positivo = o recomendado pela norma.</summary>
    private static double? SlendernessLimit(IReadOnlyDictionary<string, string> options, string key) =>
        options.TryGetValue(key, out var t) && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    private static MemberCheckResult Refuse(Member m, SteelDesignCode? code, string id, string message, CriteriaIssueKind kind = CriteriaIssueKind.Error) =>
        new(m.Id, code, Array.Empty<MemberCheck>(), new[] { new CriteriaIssue(kind, id, message) });

    /// <summary>
    /// Trecho de diagonal de X ligada no cruzamento: no nó do meio só as quatro metades das duas diagonais, alinhadas duas a
    /// duas, todas com papel de contraventamento. Na combinação de maior compressão do trecho, com a outra diagonal
    /// tracionada o cruzamento trava o trecho nos dois planos e vale o comprimento até ele (o da barra); com a outra também
    /// comprimida ou sem força, o cruzamento não trava fora do plano e vale a diagonal inteira, nos dois eixos, a favor da
    /// segurança (mesma regra das barras cruzadas da EN 1993-3-1, anexo G, que a NBR 8800 não trata). Nulo fora do X.
    /// </summary>
    internal static (double Length, CriteriaIssue Note)? CrossedLength(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        if (model.EffectiveDesign(m).Role != MemberRole.Brace)
            return null;
        var supported = model.Supports.Select(x => x.Node.Id).ToHashSet();
        foreach (var node in new[] { m.Start, m.End })
        {
            if (supported.Contains(node.Id))
                continue;
            var here = model.Members.Where(x => x.Start.Id == node.Id || x.End.Id == node.Id).ToList();
            if (here.Count != 4 || here.Any(x => model.EffectiveDesign(x).Role != MemberRole.Brace))
                continue;
            Vector3 Away(Member x) => (x.Start.Id == node.Id ? x.EndPoint - x.StartPoint : x.StartPoint - x.EndPoint).Normalized();
            var partner = here.Where(x => x.Id != m.Id).FirstOrDefault(x => Vector3.Dot(Away(x), Away(m)) < -0.99);
            var others = here.Where(x => x.Id != m.Id && x.Id != partner?.Id).ToList();
            if (partner is null || others.Count != 2 || Vector3.Dot(Away(others[0]), Away(others[1])) >= -0.99)
                continue;
            if (combinations.Count == 0)
                return null;
            var worst = combinations.Select(c => (C: c, N: forces.Stations(m.Id, c).Select(f => f.N).DefaultIfEmpty(0).Min())).MinBy(t => t.N);
            if (worst.N >= 0)
                return null;
            // A outra diagonal na mesma combinação: o menor N médio das duas metades.
            var other = others.Min(x => forces.Stations(x.Id, worst.C).Select(f => f.N).DefaultIfEmpty(0).Average());
            var ids = $"{others[0].Id} e {others[1].Id}";
            return other > 0
                ? (m.Length, new CriteriaIssue(CriteriaIssueKind.Note, "X_CRUZAMENTO", $"Diagonal de X ligada no cruzamento: na combinação {worst.C} a outra diagonal (barras {ids}) está tracionada e trava o cruzamento; flambagem com o comprimento até ele ({m.Length:0.###} m)."))
                : (m.Length + partner.Length, new CriteriaIssue(CriteriaIssueKind.Note, "X_CRUZAMENTO", $"Diagonal de X ligada no cruzamento: na combinação {worst.C} a outra diagonal (barras {ids}) não está tracionada e o cruzamento não trava fora do plano; flambagem com a diagonal inteira ({m.Length + partner.Length:0.###} m, barras {m.Id} e {partner.Id})."));
        }

        return null;
    }

    private static MemberCheckResult CheckMember(Member m, MemberDesign design, IReadOnlyDictionary<string, string> options, IDesignForces forces, IReadOnlyList<string> combinations, DesignPiece? piece, INetSections? net, double? crossedLength = null,
        Func<bool, string, double?>? interiorReaction = null)
    {
        // Peça (ADR 00197): K·L, L_b padrão e vão da flecha pela peça inteira; trecho de X, pelo cruzamento (CrossedLength).
        var length = crossedLength ?? piece?.Length ?? m.Length;
        var sagRods = SagRods(design, piece, net, length);
        if (sagRods.Count > 0)
            design = design with { LateralBuckling = (design.LateralBuckling ?? new LateralBuckling()) with { Top = new FlangeBracing { BracePositions = sagRods } } };
        // Daqui em diante Top é a mesa do z local positivo, a que M_y > 0 comprime.
        if (UpsideDown(m) && design.LateralBuckling is { } real)
            design = design with { LateralBuckling = real with { Top = real.Bottom, Bottom = real.Top } };
        if (design.ExcludeFromDesign)
            return Refuse(m, null, "FORA_DO_DIMENSIONAMENTO", "Barra fora do dimensionamento.", CriteriaIssueKind.Note);
        // Sem tipo (arquivos antigos e o exemplo do galpão gravam só o nome): o aço do catálogo pelo nome vale como aço,
        // como o concreto Cxx no ConcreteMemberDesigner.
        if (m.Material.Kind != MaterialKind.Steel && !(m.Material.Kind == MaterialKind.Unspecified && SteelGrades.Of(m.Material) is not null))
            return Refuse(m, null, "MATERIAL_NAO_ACO", $"O material \"{m.Material.Name}\" não é aço; a fachada só dimensiona aço por enquanto.");
        if (SteelGrades.Of(m.Material) is not { } grade)
            return Refuse(m, SteelDesignCode.Nbr8800, "ACO_SEM_FY", $"O aço \"{m.Material.Name}\" não está no catálogo de aços e o material não traz f_y e f_u.");
        if (!m.IsPrismatic)
            return Refuse(m, SteelDesignCode.Nbr8800, "SECAO_VARIAVEL", "Barra de seção variável: use o Anexo G (Nbr8800Tapered) à parte.");
        if (Profile(m.Section) is not { } found)
            return Refuse(m, null, "SECAO_SEM_CATALOGO", "A seção não veio de um perfil de catálogo; a fachada precisa das cotas do perfil.");
        var (profile, family) = found;
        var tube = profile.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube && m.Section.Profile?.Arrangement is null
            && family.Fabrication is Fabrication.Rolled or Fabrication.Welded or Fabrication.ColdFormed;
        if (family.Fabrication == Fabrication.ColdFormed && !tube)
            return WithPiece(ColdFormed(m, profile, grade, design, options, forces, combinations, length, piece, interiorReaction, net), piece);
        var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
        var composite = CompositeOf(m.Section, profile, family);
        if (composite is null && m.Section.Profile is { Connection: nameof(CompositeConnection.BattenPlates) or nameof(CompositeConnection.IntermittentWeld) } loose
            && !(loose.Data?.GetValueOrDefault(loose.Connection == nameof(CompositeConnection.BattenPlates) ? nameof(CompositeData.BattenSpacing) : nameof(CompositeData.WeldSpacing)) > 0))
            return Refuse(m, SteelDesignCode.Nbr8800, "COMPOSTA_SEM_ESPACAMENTO", $"Perfil \"{profile.Designation}\" composto sem o espaçamento das {(loose.Connection == nameof(CompositeConnection.BattenPlates) ? "presilhas" : "soldas")}: informe-o na seção (ABNT NBR 8800:2024, 5.3.6).");
        if (composite is null && m.Section.Profile is { Arrangement: nameof(CompositeArrangement.DoubleBox), Connection: nameof(CompositeConnection.BattenPlates) or nameof(CompositeConnection.IntermittentWeld) } apart
            && apart.Data?.GetValueOrDefault(nameof(CompositeData.Separation)) > 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "COMPOSTA_AFASTADA_PENDENTE", apart.Connection == nameof(CompositeConnection.BattenPlates)
                ? $"Perfil \"{profile.Designation}\": dois perfis afastados com presilhas são coluna com enlace (ABNT NBR 8800:2024, 5.3.6.4), e a flambagem sai da rigidez das presilhas: informe a altura (ao longo da barra) e a espessura das presilhas na seção."
                : $"Perfil \"{profile.Designation}\": dois perfis afastados com solda intermitente não formam a composta de 5.3.6.2 (só em contato ou com chapa espaçadora) nem coluna com presilhas: a força de flambagem pede análise de estabilidade (ABNT NBR 8800:2024, 5.3.6.4).");
        if (m.Section.Profile?.Arrangement is not null && composite is null)
            return Refuse(m, SteelDesignCode.Nbr8800, "SECAO_PENDENTE", $"Perfil \"{profile.Designation}\" composto: a fachada verifica a dupla cantoneira em T, em Z (estrela) e pelos vértices (estas só com força normal), dois U em I ou em caixão (soldados ou afastados com presilhas), dois I em caixão ou em cruz, I com chapas laterais, I com platabandas e alveolares, laminados e de peças iguais, por enquanto.");
        if (composite is null && profile.Shape == ProfileShape.RoundBar && m.Section.Profile?.Arrangement is null)
            return WithPiece(RoundBar(m, profile, steel, design, forces, combinations, length, options), piece);
        if (composite is null && profile.Shape == ProfileShape.Angle && profile.Section is AngleSection angle)
            return WithPiece(SingleAngle(m, profile, angle, steel, design, forces, combinations, m.Section.Profile is null, length, net, options), piece);
        if (composite is null && profile.Shape == ProfileShape.Rail)
            return Refuse(m, SteelDesignCode.Nbr8800, "TRILHO_NAO_VERIFICADO", $"Trilho \"{profile.Designation}\": a NBR 8800 não tem procedimento para o trilho como barra (o boleto, a alma e o patim não se enquadram nas Tabelas F.1 e D.1). Modele o trilho como carga sobre a viga de rolamento, que é verificada como I, I com U de capa ou caixão.");
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y;
        var lyingLb = BucklingLengths.Lying(design, length);
        Capacities cap;
        try
        {
            if ((composite is { } cs ? (lying ? null : cs.Capacities(steel, length)) : Build(profile, family, steel, lying, lying ? lyingLb : length, design.LateralBuckling?.Cb ?? 1.0)) is not { } built)
                return Refuse(m, SteelDesignCode.Nbr8800, "SECAO_PENDENTE", $"Perfil \"{profile.Designation}\": a fachada verifica I e H de mesas paralelas, U laminado, T, cantoneira simples, barra chata e tubos circulares e retangulares por enquanto.");
            cap = built;
        }
        catch (NotSupportedException e)
        {
            return Refuse(m, SteelDesignCode.Nbr8800, "FORA_DO_ALCANCE_DA_NORMA", $"Perfil \"{profile.Designation}\": {e.Message}");
        }

        if (combinations.Count == 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_COMBINACAO_ULTIMA", "Não há combinações últimas nos resultados.");

        var notes = new List<CriteriaIssue>();
        if (piece is not null)
            notes.Add(PieceNote(piece));
        if (m.Section.Profile is null)
            notes.Add(ByName(profile));
        if (m.Section.AxisOnLocalY is null && profile.Shape != ProfileShape.CircularTube)
            notes.Add(new(CriteriaIssueKind.Note, "EIXO_PRESUMIDO", "Disposição da seção não informada: considerado o perfil em pé (eixo x no y local)."));
        if (lying && profile.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeChannel or ProfileShape.Tee or ProfileShape.FlatBar)
            notes.Add(new(CriteriaIssueKind.Note, "PERFIL_DEITADO_LB", LyingNote("flexão em torno do eixo de maior inércia (M_z)", lyingLb, design)));
        if (tube && family.Fabrication == Fabrication.ColdFormed)
            notes.Add(new(CriteriaIssueKind.Note, "TUBO_COM_COSTURA_NBR8800", "Tubo com costura verificado pela NBR 8800 (paredes pela Tabela F.1, tubo circular por 5.3.4.3, D.2.6 e D.2.7)."));
        var p = profile.Properties;
        // Viga mista (Anexo L) pelo critério da barra: o momento positivo vai para a seção mista; o negativo fica no perfil.
        CompositeBeam? mixed = null;
        try
        {
            if (CompositeBeamCriteria.FromOptions(options) is { } mc)
            {
                if (composite is null && !lying && !UpsideDown(m) && profile.Shape == ProfileShape.ParallelFlangeI && profile.Section is CatalogI ci)
                {
                    var steelI = new ISection(ci.D, ci.Bf, ci.Tf, ci.Tw, ci.D - 2 * ci.Tf - 2 * ci.R, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, family.Fabrication == Fabrication.Welded);
                    mixed = new CompositeBeam(steelI, steel, mc.Slab, length, mc.BeamSpacing / 2, mc.BeamSpacing / 2, mc.Stud, mc.StudCount, mc.Shored);
                }
                else
                {
                    notes.Add(new(CriteriaIssueKind.Note, "VIGA_MISTA_SO_I", "Viga mista só com perfil I ou H em pé, simples e sem giro de 180°: a barra foi verificada como aço só.", Nbr8800.Ref("L.6.1")));
                }
            }
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            return Refuse(m, SteelDesignCode.Nbr8800, "VIGA_MISTA_CRITERIO", e.Message);
        }

        var lx = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length);
        var ly = BucklingLengths.WeakAxis(design, length);

        // Envoltória: para cada esforço, o maior valor e onde ocorre.
        var all = StationsOf(forces, m.Id, combinations);
        if (all.All(t => t.F.IsZero))
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas (ausentes ou todos nulos, como no tirante desligado na compressão).");
        if (composite?.AxialOnly is { } axialOnly && all.Any(t => Math.Abs(t.F.My) > 1e-3 || Math.Abs(t.F.Mz) > 1e-3))
            return Refuse(m, SteelDesignCode.Nbr8800, "COMPOSTA_SO_AXIAL", $"Perfil \"{profile.Designation}\": {axialOnly}");
        (string C, SectionForces F) Max(Func<SectionForces, double> pick) => all.MaxBy(t => pick(t.F));

        var checks = new List<MemberCheck>();
        void Add(string id, string title, NormReference reference, (string C, SectionForces F) at, CalcStep trail)
        {
            var u = trail.Verdict?.Utilization ?? 0.0;
            checks.Add(new MemberCheck(id, title, trail.Norm ?? reference, at.C, at.F.X, u, trail) { Forces = at.F });
        }

        var tension = Max(f => f.N);
        var compression = Max(f => -f.N);
        bool? compressed = compression.F.N < 0 ? true : tension.F.N > 0 ? false : null;
        // Na viga mista a mesa presa à laje pelos conectores impede a flambagem em torno do eixo fraco (L.1): só o eixo forte conta.
        var slenderDesign = mixed is not null ? design with { BucklingZ = BucklingAxis.WithLength(0) } : design;
        if (compressed is not null && Nbr8800.Slenderness(m, compressed, composite?.MinRadius, slenderDesign, length, SlendernessLimit(options, SlendernessKeys.Tension), SlendernessLimit(options, SlendernessKeys.Compression)) is { Exempt: false } sl)
        {
            var trail = new CalcStep
            {
                Id = "nbr8800.esbeltez",
                Title = sl.Compression ? "Esbeltez da barra comprimida" : "Esbeltez da barra tracionada",
                Formula = "L/r ≤ (L/r)_lim",
                Symbols = [new("L/r", sl.Ratio, "", "maior índice de esbeltez da barra"), new("(L/r)_lim", sl.Limit, "", sl.Reference.Item is "5.2.8.3" or "5.3.7.2" ? "limite adotado pelo responsável técnico" : "limite recomendado pela norma")],
                Value = sl.Ratio,
                Norm = sl.Reference,
                Verdict = new TrailVerdict(sl.Ratio <= sl.Limit, sl.Ratio / sl.Limit),
            };
            Add("nbr8800.esbeltez", trail.Title, sl.Reference, sl.Compression ? compression : tension, trail);
        }

        double? nt = null;
        if (tension.F.N > 0)
        {
            var r = Tension(m, composite?.Area ?? p.Area, net, steel, tension.F.N, notes, options);
            nt = r.Resistance;
            Add("nbr8800.tracao", "Tração", Nbr8800.Ref("5.2.2"), tension, r.Trail);
        }

        double? nc = null;
        if (compression.F.N < 0 && !design.SkipBuckling)
        {
            var lengths = new UnbracedLengths(lx, ly, BucklingLengths.Torsion(design, length));
            var r = cap.Buckling?.Invoke(lengths, -compression.F.N) ?? Nbr8800Compression.Resistance(cap.Compression, lengths, steel, cap.BuiltUp?.Invoke(length), -compression.F.N);
            nc = r.Resistance;
            Add("nbr8800.compressao", "Compressão", Nbr8800.Ref("5.3.2"), compression, r.Trail);
        }

        // Presilhas e solda descontínua: o espaçamento vira verificação própria (antes só aparecia na trilha da
        // compressão e não reprovava a barra). Comprimida, 5.3.6.1; tracionada, 5.2.8.2.
        if (cap.BuiltUp?.Invoke(length) is { } bu && (compression.F.N < 0 || tension.F.N > 0))
            Add("nbr8800.composta.espacamento", "Barra composta: espaçamento das ligações", Nbr8800.Ref(compression.F.N < 0 ? "5.3.6.1" : "5.2.8.2"),
                compression.F.N < 0 ? compression : tension, BuiltUpSpacing(bu, length, compression.F.N < 0
                    ? 0.75 * Math.Max(lx / cap.Compression.Rx, ly / cap.Compression.Ry) : (double?)null));
        if (cap.BuiltUp is not null && m.Section.Profile is { Connection: nameof(CompositeConnection.IntermittentWeld) } weld
            && (compression.F.N < 0 || tension.F.N > 0))
        {
            var (lw, w) = (weld.Data?.GetValueOrDefault(nameof(CompositeData.WeldLength)) ?? 0, weld.Data?.GetValueOrDefault(nameof(CompositeData.WeldLeg)) ?? 0);
            if (lw > 0 && w > 0)
                Add("nbr8800.composta.solda", "Barra composta: trecho de solda intermitente", Nbr8800.Ref("6.2.6.2.4"),
                    compression.F.N < 0 ? compression : tension, IntermittentWeldSegment(lw * 1e-3, w * 1e-3));
            else
                notes.Add(new(CriteriaIssueKind.Note, "COMPOSTA_SOLDA_SEM_DADOS", "Solda intermitente sem o comprimento do trecho ou a perna do filete: o trecho mínimo não foi conferido.", Nbr8800.Ref("6.2.6.2.4")));
        }
        // Na flexão em torno do eixo de simetria (V_y), a dupla cantoneira e os dois U em I trabalham como uma peça só se
        // as ligações passarem o fluxo de cisalhamento q = V_y·Q/I entre os perfis; cada ligação leva q·ℓ. Com solda
        // intermitente, o trecho é verificado (Tabela 9 e 6.5); com presilhas, a força vai na pendência para o
        // engenheiro conferir a presilha e a ligação dela.
        if (cap.BuiltUp is not null && m.Section.Profile is { Arrangement: nameof(CompositeArrangement.DoubleTee) or nameof(CompositeArrangement.DoubleI) } flow
            && all.MaxBy(t => Math.Abs(t.F.Vy)) is { } vMax && Math.Abs(vMax.F.Vy) > 1e-6
            && ConnectionFlow(profile, m.Section, flow, Math.Abs(vMax.F.Vy)) is { } cf)
        {
            if (flow.Connection == nameof(CompositeConnection.IntermittentWeld) && IntermittentWeldShear(cf, flow, profile, steel) is { } ws)
                Add("nbr8800.composta.fluxo", "Barra composta: trecho de solda ao fluxo de cisalhamento", Nbr8800.Ref("6.2.5.1", "Tabela 9"), vMax, ws);
            else
                notes.Add(new(CriteriaIssueKind.Note, "COMPOSTA_FLUXO_CISALHAMENTO", flow.Connection == nameof(CompositeConnection.IntermittentWeld)
                    ? $"Solda intermitente sem o comprimento do trecho ou a perna do filete: cada trecho precisa levar F = V_y·Q/I·ℓ = {cf.Force.ToString("0.##", CultureInfo.InvariantCulture)} kN (V_y = {vMax.F.Vy.ToString("0.##", CultureInfo.InvariantCulture)} kN na combinação {vMax.Combination}). Informe os dados da solda na seção."
                    : $"Cada presilha precisa levar F = V_y·Q/I·ℓ = {cf.Force.ToString("0.##", CultureInfo.InvariantCulture)} kN entre os perfis (V_y = {vMax.F.Vy.ToString("0.##", CultureInfo.InvariantCulture)} kN na combinação {vMax.Combination}, q = {cf.Flow.ToString("0.##", CultureInfo.InvariantCulture)} kN/m, ℓ = {cf.Spacing.ToString("0.###", CultureInfo.InvariantCulture)} m). Confira a presilha e a ligação dela (solda pela Tabela 9, parafusos por 6.3) para essa força: a verificação não as dimensiona.",
                    Nbr8800.Ref("6.2.5")));
        }
        // Solda contínua entre as peças: o arquivo não guarda a perna, então sai a menor que leva o fluxo.
        if (m.Section.Profile is { Connection: nameof(CompositeConnection.Welded) } joined && ContinuousWeld(profile, joined, m.Section, all, steel) is var (seam, seamLeg, seamAt))
        {
            Add("nbr8800.composta.soldacontinua", "Barra composta: solda contínua ao fluxo de cisalhamento", Nbr8800.Ref("6.2.5.1", "Tabela 9"), seamAt, seam);
            notes.Add(new(CriteriaIssueKind.Note, "COMPOSTA_SOLDA_CONTINUA", $"Solda contínua entre as peças: use filete de {(seamLeg * 1e3).ToString("0.#", CultureInfo.InvariantCulture)} mm nos dois lados, com eletrodo E70XX, em toda a barra"
                + (joined.Arrangement == nameof(CompositeArrangement.DoubleBox) ? " (nas bordas de topo, solda de penetração parcial com a mesma garganta, 0,7 da perna)." : "."), Nbr8800.Ref("6.2.5.1", "Tabela 9")));
        }
        // Com presilhas ou solda intermitente, 5.3.6.2 só vale com as ligações das pontas soldadas ou com parafusos
        // protendidos; as intermediárias não têm força a resistir na norma (o efeito delas está em 5.3.6.3).
        if (cap.Battens is { } bt)
        {
            var sheared = Max(f => Math.Abs(f.Vy));
            var n = Math.Max(0, -compression.F.N);
            if ((n > 0 || Math.Abs(sheared.F.Vy) > 1e-6) && BattenDesign(bt, cap.Compression.Iy, steel, ly, n, Math.Abs(sheared.F.Vy)) is var (battens, welded))
            {
                Add("nbr8800.composta.presilhas", "Coluna com presilhas: presilhas e soldas", Nbr8800.Ref("5.3.6.4"), n > 0 ? compression : sheared, battens);
                notes.Add(welded is { } leg
                    ? new(CriteriaIssueKind.Note, "COMPOSTA_PRESILHAS", $"Presilhas nas duas faces, nas pontas e a cada espaçamento informado, cada ponta com filete de {(leg * 1e3).ToString("0.#", CultureInfo.InvariantCulture)} mm em toda a altura da presilha (eletrodo E70XX).", Nbr8800.Ref("5.3.6.4"))
                    : new(CriteriaIssueKind.Note, "COMPOSTA_PRESILHAS_DIMENSIONAMENTO", "Coluna com presilhas (5.3.6.4): o filete só na altura da presilha não leva a cortante e o momento dela. Complete com filetes nas bordas de cima e de baixo e confira a solda à mão com as forças da verificação das presilhas, ou aumente a altura da presilha.", Nbr8800.Ref("5.3.6.4")));
            }
        }
        else if (cap.BuiltUp is not null && compression.F.N < 0)
            notes.Add(new(CriteriaIssueKind.Note, "COMPOSTA_LIGACAO_PONTAS", "Barra composta verificada por 5.3.6.2: as ligações das pontas entre os perfis devem ser soldadas ou com parafusos protendidos (superfície Classe A ou B), e isso precisa constar no projeto.", Nbr8800.Ref("5.3.6.2")));

        // Flexão em x por trecho destravado de cada mesa e por combinação: Cb do diagrama do trecho (5.4.2.3), salvo o
        // informado. Sem esforços nos pontos do trecho, Cb = 1, a favor da segurança.
        // Cada trecho é da mesa que ele trava: os da mesa superior valem para M_y > 0 (mesa superior comprimida) e os da
        // inferior para M_y < 0. Correntes só na mesa de cima não ajudam na sucção, e a mesa de baixo destravada não
        // pesa na gravidade.
        // Mão-francesa nas ligações: trava a mesa inferior nos nós de dentro da peça (nas pontas da barra, já é trecho).
        var upsideDown = UpsideDown(m);
        var (lbTop, lbBottom) = (design.LateralBuckling?.Top, design.LateralBuckling?.Bottom);
        var lower = upsideDown ? lbTop : lbBottom;
        var flyBraces = net is IFlangeBraces fb && piece is not null && lower?.UnbracedLength is null
            ? piece.Parts.SelectMany(p => fb.BottomBraces(p.Id).Select(x => p.Offset + (p.Reversed ? p.Length - x : x)))
                .Where(x => x > 1e-6 && x < length - 1e-6).Select(x => Math.Round(x, 6)).Distinct().ToList()
            : [];
        if (flyBraces.Count > 0)
        {
            lower = (lower ?? new FlangeBracing()) with { BracePositions = (lower?.BracePositions ?? []).Concat(flyBraces).Distinct().Order().ToList() };
            (lbTop, lbBottom) = upsideDown ? (lower, lbBottom) : (lbTop, lower);
            notes.Add(new(CriteriaIssueKind.Note, "MAO_FRANCESA", $"Mesa inferior travada pelas mãos-francesas das ligações em {string.Join("; ", flyBraces.Select(x => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)))} m da peça.", Aisc360.Ref("Apêndice 6, 6.3.2a")));
        }
        var segments = new[] { (Top: true, F: lbTop), (Top: false, F: lbBottom) }
            .SelectMany(t =>
            {
                var f = t.F;
                // Lb informado sem posições: vale na barra toda, e o Cb fica 1 (não se sabe onde está o trecho).
                if (f?.UnbracedLength is { } given)
                    return new[] { (A: 0.0, B: length, Lb: given, t.Top) };
                var start = 0.0;
                return (f ?? new FlangeBracing()).Segments(length).Select(lb => (A: (start += lb) - lb, B: start, Lb: lb, t.Top)).ToArray();
            })
            .ToList();
        // Na peça, os trechos correm ao longo da peça: só os que cobrem a barra contam, e o C_b lê o diagrama das vizinhas.
        var (ownA, ownB) = piece?.Range ?? (0.0, length);
        double Px(double x) => piece?.ToPiece(x) ?? x;
        SectionForces? ForcesAt(string c, double x) =>
            piece is null ? forces.ForcesAt(m.Id, c, x) : piece.At(x) is { } q ? forces.ForcesAt(q.Id, c, q.X) : null;
        var lbCbAt = new Dictionary<string, (double Lb, double Cb)?[]>();
        // M_Rd só depende de L_b, C_b e do sentido; a interação pede em cada estação de cada combinação, e montar a trilha
        // a cada pedido custava ~150 ms por barra (troca de perfil com 99 perfis levava segundos).
        var majorRd = new Dictionary<(double Lb, double Cb, bool Hogging), double>();
        double Major(double lb, double cb, bool hogging) =>
            majorRd.TryGetValue((lb, cb, hogging), out var r) ? r : majorRd[(lb, cb, hogging)] = cap.Major(lb, cb, null, hogging).Resistance;
        (double U, string C, SectionForces F, double Lb, double Cb)? flex = null;
        var pts = new SectionForces?[3];
        foreach (var c in combinations)
        {
            var stations = forces.Stations(m.Id, c);
            for (var i = 0; i < segments.Count; i++)
            {
                var (a, b, lbi, top) = segments[i];
                if (b < ownA - 1e-9 || a > ownB + 1e-9)
                    continue;
                var known = Math.Abs(b - a - lbi) < 1e-9;
                SectionForces? peak = null;
                bool Leads(SectionForces f) => (top ? f.My > 0 && mixed is null : f.My < 0) && (peak is null || Math.Abs(f.My) > Math.Abs(peak.My));
                foreach (var f in stations)
                    if (Px(f.X) >= a - 1e-9 && Px(f.X) <= b + 1e-9 && Leads(f))
                        peak = f;
                var mMax = 0.0;
                for (var j = 0; j < 3; j++)
                {
                    var x = a + 0.25 * (j + 1) * lbi;
                    pts[j] = known ? ForcesAt(c, x) : null;
                    if (pts[j] is not { } q)
                        continue;
                    mMax = Math.Max(mMax, Math.Abs(q.My));
                    if (x >= ownA - 1e-9 && x <= ownB + 1e-9 && Leads(q))
                        peak = q;
                }

                if (peak is null)
                    continue;
                mMax = Math.Max(mMax, Math.Abs(peak.My));
                var cbi = design.LateralBuckling?.Cb
                    ?? (pts[0] is not null && pts[1] is not null && pts[2] is not null && peak.My != 0
                        ? Math.Min(3.0, Nbr8800Flexure.Cb(mMax, pts[0]!.My, pts[1]!.My, pts[2]!.My))
                        : 1.0);
                var rd = Major(lbi, cbi, peak.My < 0);
                (lbCbAt.TryGetValue(c, out var row) ? row : lbCbAt[c] = new (double, double)?[segments.Count])[i] = (lbi, cbi);
                var u = Math.Abs(peak.My) / rd;
                if (peak.My != 0 && (flex is null || u > flex.Value.U))
                    flex = (u, c, peak, lbi, cbi);
            }
        }

        double? mixedRd = null, wetLoad = null;
        if (mixed is not null && Max(f => f.My) is { F.My: > 0 } positive)
        {
            // Os conectores que contam são os entre o momento nulo (ou o apoio) e a seção de momento máximo (L.6.3.1.1.2),
            // não até o meio do vão: com o máximo num patamar (vigas nos terços), só a fração até o início dele. Supõe os
            // conectores igualmente espaçados; conferido contra modelo de fibras com conectores no OpenSees.
            // Na peça (viga principal dividida nas secundárias), o diagrama é o da peça inteira, em x da peça.
            var line = (piece is null
                ? all.Where(t => t.Combination == positive.C).Select(t => t.F)
                : piece.Parts.SelectMany(q => forces.Stations(q.Id, positive.C).Select(f => f with { X = q.Offset + (q.Reversed ? q.Length - f.X : f.X) })))
                .OrderBy(f => f.X).ToList();
            var top = line.Max(f => f.My);
            var peakAt = line.Where(f => f.My >= 0.999 * top).Select(f => f.X).ToList();
            double ZeroBefore(double x) => line.Where(f => f.X < x && f.My <= 0).Select(f => f.X).DefaultIfEmpty(0).Max();
            double ZeroAfter(double x) => line.Where(f => f.X > x && f.My <= 0).Select(f => f.X).DefaultIfEmpty(length).Min();
            var shear = Math.Min(peakAt.Min() - ZeroBefore(peakAt.Min()), ZeroAfter(peakAt.Max()) - peakAt.Max());
            var counted = Math.Clamp((int)Math.Floor(mixed.StudsPerHalfSpan * shear / (length / 2) + 1e-9), 1, mixed.StudsPerHalfSpan);
            if (counted < mixed.StudsPerHalfSpan)
            {
                notes.Add(new(CriteriaIssueKind.Note, "VIGA_MISTA_CONECTORES", $"Viga mista: momento máximo a {shear:0.##} m do momento nulo, antes do meio do vão; contam {counted} dos {mixed.StudsPerHalfSpan} conectores de meio vão (espaçamento uniforme).", Nbr8800.Ref("L.6.3.1.1.2")));
                mixed = mixed with { StudsPerHalfSpan = counted };
            }

            CompositeBeamResult r;
            try
            {
                r = Nbr8800CompositeBeam.Resistance(mixed, positive.F.My);
            }
            catch (NotSupportedException e)
            {
                return Refuse(m, SteelDesignCode.Nbr8800, "FORA_DO_ALCANCE_DA_NORMA", $"Viga mista com \"{profile.Designation}\": {e.Message}");
            }

            mixedRd = r.Resistance;
            Add("nbr8800.mista", "Viga mista: momento positivo", Nbr8800.Ref("L.6.3.1.1.1"), positive, r.Trail);
            if (r.Trail.Steps.FirstOrDefault(c => c.Id == "nbr8800.mista.interacao") is { Verdict: not null } degree)
                Add("nbr8800.mista.interacao", "Viga mista: grau de interação", Nbr8800.Ref("L.6.3.1.1.2"), positive, degree);
            if (!mixed.Shored)
            {
                // Não escorada (L.5.1.2-g e -j): antes do concreto endurecer, o perfil sozinho, biapoiado, leva o próprio peso, a
                // laje fresca na faixa da viga e a sobrecarga de construção, com γ da combinação normal (a favor da segurança).
                // FLT: a fôrma de aço perpendicular à viga trava a mesa de cima; laje maciça ou fôrma paralela, não.
                var slab = mixed.Slab;
                var fresh = 25.0 * (slab.Thickness + slab.FormHeight / 2);
                var construction = options.TryGetValue(CompositeBeamKeys.ConstructionLoad, out var cl) && double.TryParse(cl, NumberStyles.Float, CultureInfo.InvariantCulture, out var q) && q >= 0 ? q : 1.0;
                var own = 78.5 * profile.Properties.Area;
                var w = 1.25 * own + (1.4 * fresh + 1.5 * construction) * (mixed.LeftWidth + mixed.RightWidth);
                wetLoad = w;
                var moment = w * length * length / 8;
                var braced = slab.Kind == SlabKind.DeckPerpendicular;
                // Sem a fôrma travando, valem os travamentos da mesa de cima do critério (vigas secundárias na principal).
                var topFlange = design.LateralBuckling?.Top;
                var lb = braced ? 0 : topFlange is not null && (topFlange.UnbracedLength is not null || topFlange.BracePositions is { Count: > 0 }) ? Math.Min(topFlange.Segments(length).Max(), length) : length;
                var stage = cap.Major(lb, braced || lb < length - 1e-9 ? 1.0 : 12.5 / 11, moment, false).Trail;
                stage.Id = "nbr8800.mista.construcao";
                stage.Title = "Viga mista não escorada: perfil sozinho na construção";
                var sag = 5 * (own + fresh * (mixed.LeftWidth + mixed.RightWidth)) * Math.Pow(length, 4) / (384 * grade.ElasticModulus * profile.Properties.Ix);
                stage.Comment = $"Biapoiada, q_d = 1,25·g_a + (1,4·25·(t_c + h_F/2) + 1,5·q_c)·b = {w:0.##} kN/m com q_c = {construction:0.##} kN/m², M_Sd = q_d·L²/8; L_b = {(braced ? "0 (fôrma de aço travando a mesa)" : $"{lb:0.##} m")}. Flecha do concreto fresco no perfil sozinho: {sag * 1000:0.#} mm (L/{length / sag:0}), para a contraflecha.";
                stage.Symbols = [.. stage.Symbols, new TrailSymbol("δ_c", sag, "m", "flecha do peso próprio e do concreto fresco, perfil sozinho")];
                Add("nbr8800.mista.construcao", stage.Title, Nbr8800.Ref("L.5.1.2"), (positive.C, positive.F with { My = moment }), stage);
            }
            // Cisalhamento longitudinal da laje (L.5.3.4 a L.5.3.6): a armadura que cruza a viga conta dos dois lados da mesa.
            var surface = Nbr8800CompositeBeam.ShearSurface.For(mixed.Slab, mixed.Steel.Bf);
            CalcStep Seam(double perSide) => Nbr8800CompositeBeam.SlabLongitudinalShear(mixed, r, surface, Math.Min(shear, length / 2), 2 * perSide, 500e3);
            var bare = Seam(0);
            double Of(string symbol) => bare.Symbols.First(x => x.Name == symbol).Value;
            var (vsd, seamMax) = (Of("v_Sd"), Of("v_Rd,max"));
            var given = options.TryGetValue(CompositeBeamKeys.TransverseSteel, out var ts) && double.TryParse(ts, NumberStyles.Float, CultureInfo.InvariantCulture, out var cm2) && cm2 > 0 ? cm2 * 1e-4 : (double?)null;
            var ratio = mixed.Slab.Kind == SlabKind.DeckPerpendicular ? 0.001 : 0.002;
            var needed = Math.Max(ratio * surface.ConcreteAreaPerLength, (vsd - bare.Value) / (500e3 / Nbr8800.GammaS)) / 2;
            if (given is not null || vsd > seamMax)
                Add("nbr8800.mista.costura", "Viga mista: cisalhamento longitudinal da laje", Nbr8800.Ref("L.5.3.4 a L.5.3.6"), positive, Seam(given ?? needed));
            var crossing = given is not null ? "Viga mista: a"
                : vsd > seamMax ? "Viga mista: o concreto da laje não leva o cisalhamento longitudinal, com qualquer armadura: aumente a laje ou reduza os conectores. A"
                : $"Viga mista: a laje precisa de {needed * 1e4:0.##} cm²/m de CA-50 cruzando a viga, em cima mais embaixo, ancorados dos dois lados (cisalhamento longitudinal, L.5.3.4 a L.5.3.6); informe a armadura no critério para verificá-la. A";
            // Com a armadura informada e sem momento negativo (biapoiada), a fissuração sobre o apoio e o negativo não se aplicam:
            // a nota fica como aviso, não pendência. O aproveitamento do negativo vai a 1 % do positivo, ruído da análise.
            var hogs = line.Min(f => f.My) < -0.01 * top;
            notes.Add(new(CriteriaIssueKind.Note, given is not null && !hogs ? "VIGA_MISTA_NOTAS" : "VIGA_MISTA_OMISSOES", crossing + " fissuração do concreto não é verificada pela barra; o momento negativo usa o perfil sozinho.", Nbr8800.Ref("Anexo L")));
        }

        // Furos das ligações na mesa tracionada (5.4.2.6): limite do momento de maior inércia na seção de cada linha de furos.
        // Momento local positivo traciona o lado negativo do eixo da alma (z em pé, y deitado). Na viga mista, o positivo é da
        // seção mista e fica de fora.
        var flange = composite is null ? FlangeOf(profile) : null;
        CalcStep? Rupture(double holes, double? moment) => Nbr8800Flexure.FlangeRupture(flange!.Value.Bf * flange.Value.Tf, holes * flange.Value.Tf, p.Wx, steel, moment);
        var flangeRows = flange is null || net is not IFlangeHoles fh ? []
            : fh.FlangeHoles(m.Id).Where(r => r.Positive || mixed is null)
                .Select(r => (r.X, r.Positive, r.Holes, Rd: Rupture(r.Holes, null)?.Value)).Where(r => r.Rd is not null).ToList();
        double Strong(SectionForces f) => lying ? f.Mz : f.My;
        double HoleRd(double x, bool negative) =>
            flangeRows.Where(r => r.Positive == negative && Math.Abs(r.X - x) < 1e-6).Min(r => r.Rd) ?? double.PositiveInfinity;
        // Sem esforços num ponto qualquer, valem os da estação mais próxima.
        var atHoles = flangeRows.Select(r => r.X).Distinct().SelectMany(x => combinations.Select(c =>
            (Combination: c, F: forces.ForcesAt(m.Id, c, x) ?? forces.Stations(m.Id, c).MinBy(f => Math.Abs(f.X - x))))
            .Where(t => t.F is not null).Select(t => (t.Combination, F: t.F! with { X = x }))).ToList();
        if (atHoles.SelectMany(t => flangeRows.Where(r => r.X == t.F.X && r.Positive == Strong(t.F) < 0 && Strong(t.F) != 0).Select(r => (T: t, R: r)))
                .OrderByDescending(q => Math.Abs(Strong(q.T.F)) / q.R.Rd).Take(1).ToList() is [var hole])
            Add("nbr8800.flexao.furos", "Flexão nos furos da mesa tracionada", Nbr8800.Ref("5.4.2.6"), hole.T, Rupture(hole.R.Holes, Strong(hole.T.F))!);

        double MxRd(string c, double x, bool hogging) => Math.Min(MxGross(c, x, hogging), lying ? double.PositiveInfinity : HoleRd(x, hogging));
        double MxGross(string c, double x, bool hogging)
        {
            if (!hogging && mixedRd is { } mr)
                return mr;
            double? least = null;
            if (lbCbAt.TryGetValue(c, out var row))
                for (var i = 0; i < segments.Count; i++)
                    if (row[i] is var (lb, cb) && segments[i].Top == !hogging && Px(x) >= segments[i].A - 1e-9 && Px(x) <= segments[i].B + 1e-9)
                        least = Math.Min(least ?? double.PositiveInfinity, Major(lb, cb, hogging));
            return least ?? Major(length, 1.0, hogging);
        }

        var my = Max(f => Math.Abs(f.Mz));
        // Viga de rolamento (critério com flecha horizontal, como o gerador de galpão grava): a força transversal da ponte
        // age no topo do trilho, acima do centro de cisalhamento, e o modelo não tem essa torção. A mesa superior leva
        // sozinha o momento em y: a resistência da seção vezes Z_mesa/min(Z_y; 1,5·W_y), que guarda a flambagem local da mesa.
        var railFlange = !lying && composite is null && m.Section.Profile?.Arrangement is null && options.ContainsKey(DeflectionKeys.HorizontalRatio)
            && profile.Shape == ProfileShape.ParallelFlangeI && profile.Section is CatalogI ri && p.Zy > 0
            ? Math.Min(1.0, ri.Tf * ri.Bf * ri.Bf / 4 / Math.Min(p.Zy, 1.5 * p.Wy)) : 1.0;
        double? minorRd = null;
        double MyRd() => minorRd ??= cap.Minor(null).Resistance * railFlange;
        if (flex is { } fx)
            Add("nbr8800.flexao.x", "Flexão em x", Nbr8800.Ref("5.4.2"), (fx.C, fx.F), cap.Major(fx.Lb, fx.Cb, Math.Abs(fx.F.My), fx.F.My < 0).Trail);
        if (Math.Abs(my.F.Mz) > 0 && railFlange < 1)
        {
            var (sd, rd) = (Math.Abs(my.F.Mz), MyRd());
            var step = new CalcStep
            {
                Id = "nbr8800.flexao.y.mesa",
                Title = "Flexão em y só na mesa superior (viga de rolamento)",
                Formula = "M_y,Rd,mesa = (b_f² · t_f / 4) / min(Z_y; 1,5·W_y) · M_y,Rd",
                Symbols = [new("Z_mesa/min(Z_y; 1,5·W_y)", railFlange, "", "fração da mesa superior na resistência em y"), new("M_y,Sd", sd, "kN·m", "momento solicitante em y")],
                Value = rd,
                Unit = "kN·m",
                Norm = Nbr8800.Ref("5.4.2"),
                Books = [new BookReference("fisher-dg7", "vigas de rolamento: força lateral da ponte na mesa superior")],
                Comment = "A força transversal da ponte age no topo do trilho; sem a torção no modelo, a mesa superior resiste sozinha ao momento em y.",
                Verdict = new TrailVerdict(sd <= rd, sd / rd),
            };
            step.Add(cap.Minor(sd).Trail);
            Add("nbr8800.flexao.y", "Flexão em y", Nbr8800.Ref("5.4.2"), my, step);
        }
        else if (Math.Abs(my.F.Mz) > 0)
            Add("nbr8800.flexao.y", "Flexão em y", Nbr8800.Ref("5.4.2"), my, cap.Minor(Math.Abs(my.F.Mz)).Trail);

        var vx = Max(f => Math.Abs(f.Vz));
        var vy = Max(f => Math.Abs(f.Vy));
        ShearResult ShearOf(ShearCheck check, (string C, SectionForces F) at, Func<SectionForces, double> pick) =>
            cap.ShearBySpan is { } bySpan
                ? bySpan(ShearSpan(forces.Stations(m.Id, at.C), at.F.X, pick, length), Math.Abs(pick(at.F)))
                : check.Check(Math.Abs(pick(at.F)));
        if (Math.Abs(vx.F.Vz) > 0)
            Add(cap.ShearZ.Id, cap.ShearZ.Title, Nbr8800.Ref("5.4.3"), vx, ShearOf(cap.ShearZ, vx, f => f.Vz).Trail);
        if (Math.Abs(vy.F.Vy) > 0)
            Add(cap.ShearY.Id, cap.ShearY.Title, Nbr8800.Ref("5.4.3"), vy, ShearOf(cap.ShearY, vy, f => f.Vy).Trail);
        // Furos na alma (formato 47) da viga I em pé: dispensa ou verificação do Anexo F; nas outras seções fica a pendência.
        if (m.WebOpenings.Count > 0 && !lying && composite is null && profile.Shape == ProfileShape.ParallelFlangeI && profile.Section is CatalogI web)
        {
            var whole = new ISection(web.D, web.Bf, web.Tf, web.Tw, web.D - 2 * web.Tf - 2 * web.R, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, family.Fabrication == Fabrication.Welded);
            var (holes, holeNotes) = SteelWebOpenings.Check(m, whole, steel, p.Zy, piece, length, combinations, forces, cap.ShearZ.Check(null).Resistance, mixed, wetLoad,
                flex is { } b ? (b.C, b.F, b.Lb, b.Cb) : null);
            checks.AddRange(holes);
            notes.AddRange(holeNotes);
        }

        if (composite?.Openings is { } openings)
        {
            // Posição das aberturas desconhecida: cada estação é verificada como se houvesse uma abertura nela.
            var (at, trail) = all.Select(t => (t, openings(steel, t.F))).MaxBy(x => x.Item2.Value);
            Add("alveolar", "Viga alveolar nas aberturas", Nbr8800.Ref("F.2"), at, trail);
            if (composite.OpeningsNote is { } adopted)
                notes.Add(new(CriteriaIssueKind.Note, "ALVEOLAR_GEOMETRIA_ADOTADA", adopted + " Seção líquida nos tês.", Nbr8800.Ref("F.2")));
        }

        // Interação nas seções com força axial e momento, ou momentos nos dois eixos; vale o maior valor.
        // A trilha é montada só para a pior seção: são centenas de milhares num galpão com ponte rolante.
        double? worst = null;
        (string C, SectionForces F) worstAt = (string.Empty, default!);
        double AxialRd(double n) => (n >= 0 ? nt : nc) ?? 1.0;
        double MinorRd(double mz, double x) => mz != 0 ? Math.Min(MyRd(), lying ? HoleRd(x, mz < 0) : double.PositiveInfinity) : 1.0;
        foreach (var t in all.Concat(atHoles))
        {
            var nRd = t.F.N >= 0 ? nt : nc;
            var combined = t.F.N != 0 && (t.F.My != 0 || t.F.Mz != 0) || t.F.My != 0 && t.F.Mz != 0;
            if (!combined || (nRd is null && t.F.N != 0))
                continue;
            var value = Nbr8800Combined.InteractionValue(t.F.N, AxialRd(t.F.N), t.F.My, MxRd(t.Combination, t.F.X, t.F.My < 0), t.F.Mz, MinorRd(t.F.Mz, t.F.X), out _);
            if (worst is null || value > worst.Value)
                (worst, worstAt) = (value, t);
        }

        if (worst is not null)
        {
            var f = worstAt.F;
            var step = Nbr8800Combined.Interaction(f.N, AxialRd(f.N), f.My, MxRd(worstAt.C, f.X, f.My < 0), f.Mz, MinorRd(f.Mz, f.X));
            Add("nbr8800.interacao", "Força axial e flexão", step.Norm!, worstAt, step);
        }

        if (design.SkipBuckling && compression.F.N < 0)
            notes.Add(new(CriteriaIssueKind.Note, "FLAMBAGEM_DESLIGADA", "Flambagem por compressão desligada na barra: compressão e interação não verificadas."));
        // 4.10.7.1.4 a): na pequena deslocabilidade, a 1ª ordem só vale com N_Sd ≤ 0,5·A·f_y nos pilares.
        var axialRatio = design.Role == MemberRole.Column && compression.F.N < 0 ? -compression.F.N / ((composite?.Area ?? p.Area) * steel.Fy) : (double?)null;
        if (SecondOrderNote(forces, axialRatio) is { } order)
            notes.Add(order);
        return new MemberCheckResult(m.Id, SteelDesignCode.Nbr8800, checks, notes);
    }

    /// <summary>
    /// Nota da ordem da análise (NBR 8800:2024, 4.10.4 e 4.10.7). Com P-Delta, nenhuma. Na análise linear, pela
    /// deslocabilidade que o programa calcula (B_2 pelo Anexo C): pequena, nota com o valor e as condições de 4.10.7.1.4
    /// (pendência quando o pilar passa de 0,5·A·f_y); média ou grande, pendência, porque os esforços pedem 2ª ordem.
    /// Sem pavimentos para o B_2, nota de 1ª ordem; fonte que não diz a ordem, nota genérica.
    /// </summary>
    /// <param name="axialRatio">N_Sd/(A·f_y) do pilar comprimido; nulo nas outras barras.</param>
    internal static CriteriaIssue? SecondOrderNote(IDesignForces forces, double? axialRatio = null)
    {
        if (forces.SecondOrder is null)
            return new(CriteriaIssueKind.Note, "ESFORCOS_DA_ANALISE", "Esforços como vieram da análise: os efeitos de 2ª ordem entram só se a análise os calculou.");
        if (forces.SecondOrder == true)
            return null;
        static string F(double v) => v.ToString("0.00", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        const string Fix = "Calcule com o botão P-Delta da aba Análise ou amplifique os esforços por B_1 e B_2 (Anexo C), com a rigidez reduzida a 80% (4.10.7.1.2).";
        return forces.Displaceability switch
        {
            null => new(CriteriaIssueKind.Note, "ESFORCOS_DE_1A_ORDEM", "Esforços de análise linear (1ª ordem), sem pavimentos para calcular a deslocabilidade (B_2): confira a estabilidade global; se a estrutura for de média ou grande deslocabilidade, " + char.ToLowerInvariant(Fix[0]) + Fix[1..], Nbr8800.Ref("4.10.7", "Anexo C")),
            ({ } b2, _) when !double.IsFinite(b2) => new(CriteriaIssueKind.Note, "ESFORCOS_SEM_2A_ORDEM", "B_2 sem valor finito em ao menos uma combinação última (a carga vertical vence a rigidez lateral em 1ª ordem, ou o deslocamento está contra a força horizontal): os esforços lineares não valem. Veja a aba Estabilidade global; calcule com o botão P-Delta da aba Análise e, se ela não convergir, enrijeça a estrutura.", Nbr8800.Ref("4.10.4", "Anexo C")),
            ({ } b2, SwayClass.Small) when axialRatio > 0.5 => new(CriteriaIssueKind.Note, "ESFORCOS_SEM_2A_ORDEM", $"Pequena deslocabilidade (B_2 máximo {F(b2)}), mas o pilar tem N_Sd = {F(axialRatio.Value)}·A·f_y, acima de 0,5·A·f_y: a 1ª ordem não vale para ele. " + Fix, Nbr8800.Ref("4.10.7.1.4")),
            ({ } b2, SwayClass.Small) => new(CriteriaIssueKind.Note, "ESFORCOS_DE_1A_ORDEM", $"Análise linear aceita: pequena deslocabilidade (B_2 máximo {F(b2)}, até 1,10). Confira que as imperfeições iniciais estão em todas as combinações últimas, inclusive as com vento, e que os momentos dos pilares e vigas-pilares comprimidos foram amplificados por B_1 (Anexo C).", Nbr8800.Ref("4.10.7.1.4")),
            ({ } b2, SwayClass.Medium) => new(CriteriaIssueKind.Note, "ESFORCOS_SEM_2A_ORDEM", $"Média deslocabilidade (B_2 máximo {F(b2)}, de 1,10 a 1,40) com esforços de 1ª ordem: a verificação usa esforços sem os efeitos de 2ª ordem. " + Fix, Nbr8800.Ref("4.10.7.1.3")),
            ({ } b2, _) => new(CriteriaIssueKind.Note, "ESFORCOS_SEM_2A_ORDEM", $"Grande deslocabilidade (B_2 máximo {F(b2)}, acima de 1,40) com esforços de 1ª ordem: a norma pede análise com não linearidade geométrica e de material; no mínimo, calcule com o botão P-Delta da aba Análise, com as imperfeições em todas as combinações com vento, e enrijeça a estrutura se puder.", Nbr8800.Ref("4.10.7.2")),
        };
    }

    private sealed record ShearCheck(string Id, string Title, Func<double?, ShearResult> Check);

    /// <summary>
    /// L_v de 5.4.3.6: distância da seção de cortante máxima (x_0) à seção mais próxima onde a cortante se anula, achada
    /// entre as seções da combinação (troca de sinal, interpolada em linha reta). Sem cortante nula na barra, o comprimento
    /// todo, a favor da segurança.
    /// </summary>
    internal static double ShearSpan(IReadOnlyList<SectionForces> stations, double x0, Func<SectionForces, double> pick, double length)
    {
        var best = length;
        for (var i = 0; i + 1 < stations.Count; i++)
        {
            var (a, b) = (stations[i], stations[i + 1]);
            var (va, vb) = (pick(a), pick(b));
            double? zero = va == 0 ? a.X : vb == 0 ? b.X : va * vb < 0 ? a.X + (b.X - a.X) * va / (va - vb) : null;
            if (zero is { } z && Math.Abs(z - x0) > 1e-9)
                best = Math.Min(best, Math.Abs(z - x0));
        }

        return best;
    }

    /// <summary>
    /// Resistências da seção no sistema local: Major em torno do y local (M_y; o último argumento diz se M_y &lt; 0, que
    /// comprime a face +z), Minor em torno do z local (M_z).
    /// </summary>
    private sealed record Capacities(
        CompressionSection Compression,
        Func<double, double, double?, bool, FlexureResult> Major,
        Func<double?, FlexureResult> Minor,
        ShearCheck ShearZ,
        ShearCheck ShearY)
    {
        /// <summary>Barra composta (5.3.6) pelo comprimento; nulo nas seções simples.</summary>
        public Func<double, BuiltUpMember>? BuiltUp { get; init; }

        /// <summary>Compressão com N_e de outro procedimento (coluna com presilhas, 5.3.6.4), no lugar de 5.3.5 e 5.3.6.3.</summary>
        public Func<UnbracedLengths, double, CompressionResult>? Buckling { get; init; }

        /// <summary>Presilhas da coluna com enlace; nulo nas outras seções.</summary>
        public Battens? Battens { get; init; }

        /// <summary>Cortante que depende do trecho L_v entre a cortante máxima e a nula (tubo circular, 5.4.3.6): (L_v, V).</summary>
        public Func<double, double?, ShearResult>? ShearBySpan { get; init; }
    }

    /// <summary>Presilhas nas duas faces: distância entre os centros dos perfis, espaçamento, altura e espessura (m), e a inércia de um perfil no próprio eixo (m⁴).</summary>
    private sealed record Battens(double Chords, double Spacing, double Height, double Thickness, double ChordInertia)
    {
        /// <summary>1/S_v do painel (Timoshenko e Gere, 2.18), 1/kN, com as presilhas das duas faces.</summary>
        public double Flexibility(CodeSteel steel) => BuiltUpAnalysis.BattenFlexibility(Spacing, Chords, ChordInertia, Inertia, steel.E);

        /// <summary>Inércia das presilhas de um nível, nas duas faces (m⁴).</summary>
        public double Inertia => 2 * Thickness * Math.Pow(Height, 3) / 12;
    }

    /// <summary>
    /// Presilhas da coluna com enlace pela EN 1993-1-1:2005, 6.4.1 e 6.4.3: à cortante da análise soma-se π·M/L, com
    /// M = N·(L/500)/(1 − N/N_cr − N/S_v), e cada presilha leva a cortante T = V·a/(2·h_0) e o momento T·h_0/2 (pontos de
    /// inflexão no meio dos painéis e das presilhas). A perna do filete é a menor que serve só na altura da presilha, com o
    /// momento no centro do perfil, a favor da segurança; nula quando nenhuma serve.
    /// </summary>
    private static (CalcStep Step, double? Leg) BattenDesign(Battens b, double inertia, CodeSteel steel, double length, double force, double shear)
    {
        var ne = BuiltUpAnalysis.ShearFlexible(Math.PI * Math.PI * steel.E * inertia / (length * length), b.Flexibility(steel)).Value;
        // Perto de N_e a compressão já reprova; o teto só evita a divisão por zero.
        var initial = force * length / 500 / Math.Max(1 - force / ne, 0.01);
        var v = shear + Math.PI * initial / length;
        var t = v * b.Spacing / (2 * b.Chords);
        var m = t * b.Chords / 2;
        var mrd = steel.Fy * b.Thickness * b.Height * b.Height / 6 / Nbr8800.GammaA1;
        var plate = Nbr8800Connections.ElementShear(b.Thickness * b.Height, b.Thickness * b.Height, steel, t);
        var u = Math.Max(m / mrd, t / plate.Resistance);
        var step = new CalcStep
        {
            Id = "nbr8800.composta.presilhas",
            Title = "Coluna com presilhas: cada presilha",
            Formula = "V = V_Sd + π·M/L, M = N·(L/500)/(1 − N/N_e); T = V·a/(2·h_0), M_p = T·h_0/2 ≤ f_y·t·h²/(6·γ_a1)",
            Symbols =
            [
                new("N", force, "kN", "maior compressão"), new("N_e", ne, "kN", "flambagem no eixo das presilhas"), new("V_Sd", shear, "kN", "maior cortante no plano das presilhas"),
                new("V", v, "kN", "cortante da coluna com enlace"), new("a", b.Spacing, "m", "espaçamento das presilhas"), new("h_0", b.Chords, "m", "distância entre os centros dos perfis"),
                new("T", t, "kN", "cortante em cada presilha"), new("M_p", m, "kN·m", "momento em cada presilha"), new("M_Rd", mrd, "kN·m", "presilha no regime elástico"),
            ],
            Value = m,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.3.6.4"),
            Comment = "Forças nas presilhas pela EN 1993-1-1:2005, 6.4.1 e 6.4.3; a NBR 8800 pede análise, sem dar a expressão.",
            Verdict = new TrailVerdict(u <= 1 + 1e-9, u),
        };
        step.Add(plate.Trail);
        // Filete em linha na altura h: T/h ao longo dele e 6·M_p/h² na ponta, atravessado.
        var q = Math.Sqrt(Math.Pow(t / b.Height, 2) + Math.Pow(6 * m / (b.Height * b.Height), 2));
        double leg = Nbr8800Connections.MinFilletLeg(b.Thickness), max = Math.Max(leg, Nbr8800Connections.MaxFilletLeg(b.Thickness));
        while (Nbr8800Connections.FilletWeld(leg, 1, 485e3).Resistance < q && leg < max - 1e-9)
            leg = Math.Min(leg + 0.001, max);
        var weld = Nbr8800Connections.FilletWeld(leg, 1, 485e3, force: q);
        if (weld.Resistance < q)
            return (step, null);
        weld.Trail.Comment = "Filete só na altura da presilha, por metro: F = √((T/h)² + (6·M_p/h²)²).";
        step.Add(weld.Trail);
        return (step, leg);
    }

    /// <summary>Seção composta que a fachada verifica: resistências pelo comprimento e área bruta.</summary>
    private sealed record Composite(Func<CodeSteel, double, Capacities> Capacities, double Area)
    {
        /// <summary>Alveolares (ADR 0053): verificação nas aberturas com M_y e V_z da estação, e a nota da geometria adotada.</summary>
        public Func<CodeSteel, SectionForces, CalcStep>? Openings { get; init; }

        public string? OpeningsNote { get; init; }

        /// <summary>Só esforço normal e cortante verificados: com momento na barra, ela volta não verificada com este motivo.</summary>
        public string? AxialOnly { get; init; }

        /// <summary>Raio de giração do eixo principal de menor inércia, quando ele é inclinado em relação aos locais (esbeltez de 5.2.8 e 5.3.7).</summary>
        public double? MinRadius { get; init; }
    }

    /// <summary>
    /// Coluna de dois perfis afastados com presilhas (5.3.6.4): N_e no eixo livre (y da compressão, perpendicular às
    /// presilhas) pela deformação por cisalhamento do painel (<see cref="BuiltUpAnalysis"/>), N_e no outro eixo e por
    /// torção como seção cheia; χ e N_c,Rd por 5.3.2 a 5.3.4.
    /// </summary>
    private static CompressionResult BattenedColumn(CompressionSection s, CodeSteel steel, UnbracedLengths l, double force, Battens b)
    {
        var nex = Math.PI * Math.PI * steel.E * s.Ix / (l.Lx * l.Lx);
        var ney0 = Math.PI * Math.PI * steel.E * s.Iy / (l.Ly * l.Ly);
        var gamma = b.Flexibility(steel);
        var shear = BuiltUpAnalysis.ShearFlexible(ney0, gamma);
        var nez = (Math.PI * Math.PI * steel.E * s.Cw / (l.Lz * l.Lz) + steel.G * s.J) / (s.R0 * s.R0);
        var (ne, mode) = new[] { (nex, "flexão em x"), (shear.Value, "flexão no eixo das presilhas"), (nez, "torção") }.MinBy(t => t.Item1);
        var detail = new CalcStep
        {
            Id = "nbr8800.compressao.presilhas",
            Title = "Coluna com presilhas: força de flambagem",
            Formula = "N_e = min(N_ex; N_e0,y/(1 + N_e0,y·γ1); N_ez), γ1 = a²/(24·E·I1) + a·b/(12·E·I_b)",
            Symbols =
            [
                new("N_ex", nex, "kN", "flexão no eixo sem presilhas"), new("a", b.Spacing, "m", "espaçamento das presilhas"),
                new("b", b.Chords, "m", "distância entre os eixos dos perfis"), new("I1", b.ChordInertia, "m⁴", "inércia de um perfil no próprio eixo"),
                new("I_b", b.Inertia, "m⁴", "presilhas de um nível, nas duas faces"), new("γ1", gamma, "1/kN", "flexibilidade do painel"),
                new("N_ez", nez, "kN", "torção"),
            ],
            Value = ne,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.3.6.4"),
            Books = [new BookReference("timoshenko-gere-1961", "seção 2.18, barras compostas")],
        };
        detail.Add(shear);
        return Nbr8800Compression.ResistanceFromNe(s, ne, mode, steel, force, detail);
    }

    /// <summary>Fluxo de cisalhamento entre os perfis da composta: q = V·Q/I e a força em cada ligação, q·ℓ.</summary>
    private sealed record CompositeFlow(double Flow, double Force, double Spacing, double Q, double Inertia, double Shear);

    /// <summary>
    /// q = V_y·Q/I, com I da composta em torno do eixo de simetria e Q = A·d de um perfil, d pelo teorema dos eixos
    /// paralelos: I = 2·(I_0 + A·d²). Nulo sem espaçamento ou com a inércia gravada menor que a das peças.
    /// </summary>
    private static CompositeFlow? ConnectionFlow(CatalogProfile profile, Section section, CatalogReference r, double shear)
    {
        var p = profile.Properties;
        var own = r.Arrangement == nameof(CompositeArrangement.DoubleTee) && r.Data?.GetValueOrDefault(nameof(CompositeData.SwapLegs)) is > 0 ? p.Ix : p.Iy;
        var spacing = (r.Data?.GetValueOrDefault(r.Connection == nameof(CompositeConnection.BattenPlates) ? nameof(CompositeData.BattenSpacing) : nameof(CompositeData.WeldSpacing)) ?? 0) * 1e-3;
        var d2 = (section.InertiaZ / 2 - own) / p.Area;
        if (spacing <= 0 || d2 <= 0)
            return null;
        var q = p.Area * Math.Sqrt(d2);
        var flow = shear * q / section.InertiaZ;
        return new(flow, flow * spacing, spacing, q, section.InertiaZ, shear);
    }

    /// <summary>
    /// Trecho de solda intermitente ao fluxo de cisalhamento: F_Sd = q·ℓ contra o filete (6.2.5.1, Tabela 9) com eletrodo
    /// E70XX (f_w = 485 MPa, compatível com os aços estruturais usuais pela Tabela 8) e contra o metal-base do perfil ao
    /// longo do trecho (6.5.5), com um filete por perfil em cada trecho, a favor da segurança.
    /// </summary>
    private static CalcStep? IntermittentWeldShear(CompositeFlow f, CatalogReference r, CatalogProfile profile, CodeSteel steel)
    {
        double lw = (r.Data?.GetValueOrDefault(nameof(CompositeData.WeldLength)) ?? 0) * 1e-3, w = (r.Data?.GetValueOrDefault(nameof(CompositeData.WeldLeg)) ?? 0) * 1e-3;
        double? t = profile.Section switch { AngleSection a => a.T, TaperedChannelSection u => u.Tw, _ => null };
        if (lw <= 0 || w <= 0 || t is not { } tp)
            return null;
        var weld = Nbr8800Connections.FilletWeld(w, Nbr8800Connections.FilletEffectiveLength(lw, w), 485e3, force: f.Force);
        var basePlate = Nbr8800Connections.ElementShear(tp * lw, tp * lw, steel, f.Force);
        var rd = Math.Min(weld.Resistance, basePlate.Resistance);
        var step = new CalcStep
        {
            Id = "nbr8800.composta.fluxo",
            Title = "Barra composta: trecho de solda ao fluxo de cisalhamento",
            Formula = "q = V_y·Q/I; F_Sd = q·ℓ ≤ min(F_w,Rd; 0,6·f_y·t·ℓ_w/γ_a1)",
            Symbols =
            [
                new("V_y", f.Shear, "kN", "maior cortante no eixo de simetria"), new("Q", f.Q, "m³", "momento estático de um perfil"),
                new("I", f.Inertia, "m⁴", "inércia da composta no eixo de simetria"), new("q", f.Flow, "kN/m", "fluxo de cisalhamento"),
                new("ℓ", f.Spacing, "m", "espaçamento dos trechos"), new("F_Sd", f.Force, "kN", "força num trecho"),
            ],
            Value = f.Force,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.2.5.1", "Tabela 9"),
            Verdict = new TrailVerdict(f.Force <= rd * (1 + 1e-9), f.Force / rd),
            Comment = "Eletrodo E70XX (f_w = 485 MPa) e um filete por perfil em cada trecho, a favor da segurança.",
        };
        step.Add(weld.Trail);
        step.Add(basePlate.Trail);
        return step;
    }

    /// <summary>
    /// Solda contínua entre as peças da composta, com dois filetes por junta: q = V·Q/I. Platabanda, U de capa e chapas laterais: Q da
    /// peça presa em torno do centro da composta (nas chapas laterais, o da mesa inteira, como no caixão que dá a resistência,
    /// sem a alma do I), com V no plano da alma. Duas peças iguais (caixão, 2U em I, 2L em T): Q = A·d de uma peça, pelo teorema
    /// dos eixos paralelos, com V perpendicular à junta; no plano da junta cada peça leva a sua metade e nada passa de uma à outra.
    /// Nas seções fechadas soma o fluxo da torção, q_T = T/(2·A_m) (Bredt), igual em todo filete da célula. A perna é a menor, em
    /// mm inteiros, entre a mínima da Tabela 11 e a máxima de 6.2.6.2.2 que leva q; se nem a máxima leva, a verificação reprova.
    /// Nulo nas outras disposições e sem esforço na junta.
    /// </summary>
    // shortcut: no perfil aberto (2U em I, platabandas) a torção não entra na solda; somar o fluxo secundário se a torção governar.
    private static (CalcStep Step, double Leg, (string Combination, SectionForces F) At)? ContinuousWeld(CatalogProfile profile, CatalogReference r, Section section,
        IReadOnlyList<(string Combination, SectionForces F)> all, CodeSteel steel)
    {
        double Mm(string key) => (r.Data?.GetValueOrDefault(key) ?? 0) * 1e-3;
        var onSide = section.AxisOnLocalY == SectionAxis.Y;
        var (strong, weak) = onSide ? (section.InertiaZ, section.InertiaY) : (section.InertiaY, section.InertiaZ);
        var p = profile.Properties;
        // Peças presas ao I: área, ordenada do centro a partir do centro do I, e espessura mais fina da junta.
        List<(double A, double Y, double T)> parts = [];
        // Juntas: momento estático e espessura mais fina.
        List<(double Q, double T)> seams = [];
        double inertia = strong, thinnest = 0;
        switch (r.Arrangement, profile.Section)
        {
            case (nameof(CompositeArrangement.FlangePlates), CatalogI i):
                double ts = Mm(nameof(CompositeData.PlateThickness)), ti = Mm(nameof(CompositeData.BottomPlateThickness));
                if (ts > 0)
                    parts.Add((Mm(nameof(CompositeData.PlateWidth)) * ts, (i.D + ts) / 2, Math.Min(ts, i.Tf)));
                if (ti > 0)
                    parts.Add((Mm(nameof(CompositeData.BottomPlateWidth)) * ti, -(i.D + ti) / 2, Math.Min(ti, i.Tf)));
                break;
            case (nameof(CompositeArrangement.CapChannel), CatalogI i) when r.Second is { } second
                && ProfileCatalogs.FindAll(second).FirstOrDefault(c => c.Shape is ProfileShape.TaperedFlangeChannel) is { } cap:
                var tw = cap["tw"] * 1e-3;
                parts.Add((cap.Properties.Area, i.D / 2 + tw - cap.Properties.CentroidX, Math.Min(tw, i.Tf)));
                break;
            case (nameof(CompositeArrangement.SidePlates), CatalogI i) when Mm(nameof(CompositeData.PlateThickness)) is > 0 and var tp:
                seams.Add((i.Bf * i.Tf * (i.D - i.Tf) / 2, thinnest = Math.Min(tp, i.Tf)));
                break;
            case (nameof(CompositeArrangement.DoubleBox) or nameof(CompositeArrangement.DoubleI) or nameof(CompositeArrangement.DoubleTee), _)
                when (r.Second is null || r.Second == profile.Designation) && profile.Section switch
                {
                    AngleSection a => (a.T, a.T),
                    TaperedChannelSection u => (r.Arrangement == nameof(CompositeArrangement.DoubleI) ? u.Tw : u.Tf, Math.Min(u.Tf, u.Tw)),
                    CatalogI i => (i.Tf, Math.Min(i.Tf, i.Tw)),
                    _ => (0.0, 0.0),
                } is ( > 0, _) and var (t, wall):
                var own = r.Arrangement == nameof(CompositeArrangement.DoubleTee) && r.Data?.GetValueOrDefault(nameof(CompositeData.SwapLegs)) is > 0 ? p.Ix : p.Iy;
                (inertia, thinnest) = (weak, r.Arrangement == nameof(CompositeArrangement.DoubleBox) ? wall : 0);
                seams.Add((p.Area * Math.Sqrt(Math.Max(0, (weak / 2 - own) / p.Area)), t));
                onSide = !onSide;
                break;
        }

        if (parts.Count > 0)
        {
            var centroid = parts.Sum(x => x.A * x.Y) / (p.Area + parts.Sum(x => x.A));
            seams.AddRange(parts.Select(x => (x.A * Math.Abs(x.Y - centroid), x.T)));
        }

        if (seams.Count == 0 || inertia <= 0)
            return null;
        // Célula única (o I das chapas laterais fica no eixo, sem fluxo na alma): a maior τ por unidade de torque está na parede mais
        // fina, e o fluxo é τ·t.
        var perTorque = thinnest > 0 && all.Max(x => Math.Abs(x.F.T)) > TorqueNoise
            ? (CompositeSection.From(r, d => ProfileCatalogs.WithUser.SelectMany(c => c.Profiles).FirstOrDefault(x => x.Designation == d))?.ShearPerTorque ?? 0) * thinnest : 0;
        double Shear(SectionForces f) => Math.Abs(onSide ? f.Vy : f.Vz);
        (CalcStep Step, double Leg, (string, SectionForces) At)? worst = null;
        foreach (var (q, t) in seams)
        {
            double PerFillet(SectionForces f) => Shear(f) * q / inertia / 2 + Math.Abs(f.T) * perTorque;
            var at = all.MaxBy(x => PerFillet(x.F));
            var (shear, torque, flow) = (Shear(at.F), perTorque > 0 ? Math.Abs(at.F.T) : 0, PerFillet(at.F));
            if (shear <= 1e-6 && torque <= TorqueNoise)
                continue;
            var basePlate = Nbr8800Connections.ElementShear(t, t, steel, flow);
            double leg = Nbr8800Connections.MinFilletLeg(t), max = Math.Max(leg, Nbr8800Connections.MaxFilletLeg(t));
            ConnectionResult Weld(double w) => Nbr8800Connections.FilletWeld(w, 1, 485e3, force: flow);
            while (Weld(leg).Resistance < flow && leg < max - 1e-9)
                leg = Math.Min(leg + 0.001, max);
            var weld = Weld(leg);
            var rd = Math.Min(weld.Resistance, basePlate.Resistance);
            var step = new CalcStep
            {
                Id = "nbr8800.composta.soldacontinua",
                Title = "Barra composta: solda contínua ao fluxo de cisalhamento",
                Formula = (torque > 0 ? "q = V·Q/I; q_T = T/(2·A_m); q/2 + q_T" : "q = V·Q/I; q/2") + " ≤ min(F_w,Rd; 0,6·f_y·t/γ_a1), por metro",
                Symbols =
                [
                    new("V", shear, "kN", "cortante"), new("Q", q, "m³", "momento estático da peça presa"), new("I", inertia, "m⁴", "inércia da composta"),
                    new("q", shear * q / inertia, "kN/m", "fluxo de cisalhamento"),
                    .. torque > 0 ? new TrailSymbol[] { new("T", torque, "kN·m", "momento de torção na mesma seção"), new("q_T", torque * perTorque, "kN/m", "fluxo da torção na célula (Bredt)") } : [],
                    new("w", leg, "m", "perna do filete adotada"), new("t", t, "m", "parte mais fina da junta"),
                ],
                Value = flow,
                Unit = "kN/m",
                Norm = Nbr8800.Ref("6.2.5.1", "Tabela 9"),
                Verdict = new TrailVerdict(flow <= rd * (1 + 1e-9), flow / rd),
                Comment = $"Filete de {(leg * 1e3).ToString("0.#", CultureInfo.InvariantCulture)} mm nos dois lados da peça, com eletrodo E70XX (f_w = 485 MPa): a menor perna que leva o fluxo.",
            };
            step.Add(weld.Trail);
            step.Add(basePlate.Trail);
            if (worst is null || leg > worst.Value.Leg || leg == worst.Value.Leg && step.Verdict.Utilization > worst.Value.Step.Verdict!.Utilization)
                worst = (step, leg, at);
        }

        return worst;
    }

    /// <summary>Trecho de solda intermitente de filete: comprimento efetivo de pelo menos 4·w e 40 mm (6.2.6.2.4).</summary>
    internal static CalcStep IntermittentWeldSegment(double length, double leg)
    {
        var min = Math.Max(4 * leg, 0.040);
        return new CalcStep
        {
            Id = "nbr8800.composta.solda",
            Title = "Barra composta: trecho de solda intermitente",
            Formula = "ℓ_w ≥ 4 · w e ℓ_w ≥ 40 mm",
            Symbols = [new("ℓ_w", length, "m", "comprimento do trecho"), new("w", leg, "m", "perna do filete"), new("ℓ_w,min", min, "m", "comprimento mínimo")],
            Value = length,
            Unit = "m",
            Norm = Nbr8800.Ref("6.2.6.2.4"),
            Verdict = new TrailVerdict(length >= min - 1e-12, min / length),
        };
    }

    /// <summary>
    /// Espaçamento das ligações entre os perfis da composta (presilhas ou trechos de solda): ℓ/r_min de um perfil até
    /// 3/4 da maior esbeltez da composta na compressão (5.3.6.1) ou até 300 na tração (5.2.8.2), e na compressão pelo
    /// menos duas ligações intermediárias, o que pede ℓ ≤ L/3 (5.3.6.1).
    /// </summary>
    internal static CalcStep BuiltUpSpacing(BuiltUpMember b, double length, double? compressionLimit)
    {
        var component = b.Spacing / b.ComponentMinRadius;
        var limit = compressionLimit ?? 300;
        var u = component / limit;
        if (compressionLimit is not null)
            u = Math.Max(u, b.Spacing / (length / 3));
        var max = Math.Min(limit * b.ComponentMinRadius, compressionLimit is null ? double.PositiveInfinity : length / 3);
        return new CalcStep
        {
            Id = "nbr8800.composta.espacamento",
            Title = "Barra composta: espaçamento das ligações",
            Formula = compressionLimit is null ? "ℓ / r_min ≤ 300" : "ℓ / r_min ≤ 3/4 · (L/r)0; ℓ ≤ L/3 (duas ligações intermediárias)",
            Symbols =
            [
                new("ℓ", b.Spacing, "m", "distância entre ligações"), new("r_min", b.ComponentMinRadius, "m", "raio mínimo de um perfil"),
                new("ℓ/r_min", component, "", "esbeltez de um perfil entre ligações"), new("limite", limit, "", compressionLimit is null ? "tração" : "3/4 · (L/r)0"),
            ],
            Value = component,
            Norm = Nbr8800.Ref(compressionLimit is null ? "5.2.8.2" : "5.3.6.1"),
            Verdict = new TrailVerdict(u <= 1 + 1e-9, u),
            Comment = $"Espaçamento máximo: {max.ToString("0.###", CultureInfo.InvariantCulture)} m.",
        };
    }

    /// <summary>
    /// Compostas laminadas que a fachada verifica, ou nulo (outra disposição, peças diferentes, ligação genérica):
    /// dupla cantoneira em T, dois U em I ou em caixão (abas para dentro, soldados), I com chapas laterais e I com
    /// chapas nas mesas (platabandas), U de capa (segundo perfil). Os dados da composta vêm em mm.
    /// </summary>
    private static Composite? CompositeOf(Section section, CatalogProfile profile, ProfileFamily family)
    {
        // I soldado monossimétrico de catálogo (VSM, NBR 5884): o mesmo caminho do I de mesas desiguais composto, soldado.
        if (section.Profile is null or { Arrangement: null } && profile.Section is MonosymmetricISection ms)
        {
            var thin = ms.Bfs * ms.Tfs <= ms.Bfi * ms.Tfi ? (ms.Bfs, ms.Tfs) : (ms.Bfi, ms.Tfi);
            return MonoI(section, new CatalogI(ms.D, thin.Item1, ms.Tw, thin.Item2), profile.Properties, (ms.Bfs, ms.Tfs), (ms.Bfi, ms.Tfi), ms.D, [], null, welded: true);
        }

        if (section.Profile is not { Arrangement: { } arrangementName } r || family.Fabrication != Fabrication.Rolled
            || r.Second is not null && r.Second != r.Designation && arrangementName != nameof(CompositeArrangement.CapChannel)
            || !Enum.TryParse<CompositeArrangement>(arrangementName, out var arrangement)
            || !Enum.TryParse<CompositeConnection>(r.Connection, out var connection))
            return null;
        double Mm(string key) => (r.Data?.TryGetValue(key, out var v) == true ? v : 0) * 1e-3;
        var p = profile.Properties;
        // Com presilhas ou solda intermitente valem 5.3.6.1 a 5.3.6.3, pelo espaçamento gravado; soldadas, uma peça só.
        double? spacing = connection switch
        {
            CompositeConnection.Welded or CompositeConnection.None => null,
            CompositeConnection.BattenPlates when Mm(nameof(CompositeData.BattenSpacing)) > 0 => Mm(nameof(CompositeData.BattenSpacing)),
            CompositeConnection.IntermittentWeld when Mm(nameof(CompositeData.WeldSpacing)) > 0 => Mm(nameof(CompositeData.WeldSpacing)),
            _ => -1,
        };
        if (spacing < 0)
            return null;
        Func<double, BuiltUpMember>? BuiltUp(BuiltUpKind kind, double rmin) => spacing is { } l
            ? L => new BuiltUpMember(kind, BuiltUpConnection.WeldedOrPretensioned, l, rmin, Math.Max(0, (int)Math.Ceiling(L / l - 1e-9) - 1))
            : null;
        var gap = Mm(nameof(CompositeData.Separation));

        switch (arrangement, profile.Section)
        {
            case (CompositeArrangement.DoubleTee, AngleSection angle):
            {
                var swap = Mm(nameof(CompositeData.SwapLegs)) != 0;
                var a = swap
                    ? new BuiltUpSections.Angle(p.Area, p.Iy, p.Ix, p.CentroidY, p.CentroidX, p.J, angle.B, angle.A, angle.T, p.Rmin)
                    : new BuiltUpSections.Angle(p.Area, p.Ix, p.Iy, p.CentroidX, p.CentroidY, p.J, angle.A, angle.B, angle.T, p.Rmin);
                // Abas horizontais embaixo no catálogo: M_y > 0 comprime as pontas das abas verticais (D.2.4).
                return new((steel, length) => new(BuiltUpSections.DoubleAngleT(a, gap),
                    (lb, _, m, hogging) => Nbr8800FlexureShapes.DoubleAngle(a, gap, steel, lb, !hogging, m),
                    m => Nbr8800FlexureShapes.DoubleAngleMinorAxis(a, gap, steel, length, m),
                    new("nbr8800.cortante.abas", "Cortante nas abas verticais", v => Nbr8800Shear.DoubleAngle(a, steel, v)),
                    new("nbr8800.cortante.mesa", "Cortante nas abas horizontais", v => Nbr8800Shear.DoubleAngleFlange(a, steel, v)))
                { BuiltUp = BuiltUp(BuiltUpKind.TwoAnglesT, a.MinRadius) }, 2 * p.Area);
            }

            case (CompositeArrangement.DoubleStar or CompositeArrangement.DoubleVertex, AngleSection angle):
            {
                // Duas cantoneiras em Z (estrela, com folga entre os dorsos das abas verticais) ou opostas pelos vértices
                // (folga nas duas direções): seção de simetria pontual, com o centro de cisalhamento no centro geométrico, e
                // eixos principais inclinados. Centro da cantoneira de cima (abas como no catálogo): na estrela, dorso da aba
                // vertical a g/2 e envolvente centrada na altura; nos vértices, canto em (g/2, g/2); a outra é a mesma girada
                // de 180°. I_x, I_y e I_xy da dupla pelos eixos paralelos; I_1 e I_2 pelo círculo de Mohr.
                var (xa, ya) = arrangement == CompositeArrangement.DoubleStar
                    ? (gap / 2 + p.CentroidX, p.CentroidY - angle.A / 2)
                    : (gap / 2 + p.CentroidX, gap / 2 + p.CentroidY);
                double ix = 2 * (p.Ix + p.Area * ya * ya), iy = 2 * (p.Iy + p.Area * xa * xa), ixy = 2 * (p.Ixy + p.Area * xa * ya);
                var radius = Math.Sqrt(Math.Pow((ix - iy) / 2, 2) + ixy * ixy);
                double i1 = (ix + iy) / 2 + radius, i2 = (ix + iy) / 2 - radius;
                // Sem empenamento (C_w = 0, a favor da segurança) e J das duas peças: torção pura com r_0² = (I_1 + I_2)/A.
                var compression = new CompressionSection(2 * p.Area, i1, i2, 2 * p.J, 0.0)
                {
                    Elements = [new PlateElement("aba vertical", angle.A, angle.T, PlateGroup.AL3, 2), new PlateElement("aba horizontal", angle.B, angle.T, PlateGroup.AL3, 2)],
                };
                var a = new BuiltUpSections.Angle(p.Area, p.Ix, p.Iy, p.CentroidX, p.CentroidY, p.J, angle.A, angle.B, angle.T, p.Rmin);
                var name = arrangement == CompositeArrangement.DoubleStar ? "em Z (estrela)" : "pelos vértices";
                return new((steel, length) =>
                {
                    var builtUp = BuiltUp(BuiltUpKind.Other, p.Rmin);
                    return new(compression,
                        (_, _, _, _) => throw new InvalidOperationException(),
                        _ => throw new InvalidOperationException(),
                        new("nbr8800.cortante.abas", "Cortante nas abas verticais", v => Nbr8800Shear.DoubleAngle(a, steel, v)),
                        new("nbr8800.cortante.mesa", "Cortante nas abas horizontais", v => Nbr8800Shear.DoubleAngleFlange(a, steel, v)))
                    {
                        BuiltUp = builtUp,
                        // Eixos principais inclinados em relação aos locais: o maior K·L dos dois vale nos dois eixos (como na
                        // cantoneira simples), e a barra composta (5.3.6.3) no eixo de menor inércia.
                        Buckling = (l, n) =>
                        {
                            var kl = Math.Max(l.Lx, l.Ly);
                            return Nbr8800Compression.Resistance(compression, new UnbracedLengths(kl, kl, l.Lz), steel, builtUp?.Invoke(length), n);
                        },
                    };
                }, 2 * p.Area)
                {
                    AxialOnly = $"dupla cantoneira {name} verificada só com força normal e cortante; a flexão de eixos principais inclinados com as duas peças não tem procedimento na ABNT NBR 8800:2024.",
                    MinRadius = Math.Sqrt(i2 / (2 * p.Area)),
                };
            }

            case (CompositeArrangement.DoubleI, TaperedChannelSection u):
            {
                // Dois U costas com costas: um I de mesas 2·b_f + folga e alma 2·t_w. Sem solda contínua, a flexão em x
                // é a soma dos dois U, cada um com a sua FLT (as presilhas não formam a seção I).
                var welded = spacing is null;
                // Área e inércia da composta gravadas na seção (calculadas pelo catálogo com a folga).
                var (area, iy) = (section.Area, section.InertiaZ);
                var h = u.D - 2 * u.Tf - 2 * u.RootRadius;
                var both = new ISection(u.D, 2 * u.Bf + gap, u.Tf, 2 * u.Tw, h, area, 2 * p.Ix, iy, 2 * p.J, 2 * p.Wx, 2 * p.Zx);
                var one = new ISection(u.D, u.Bf, u.Tf, u.Tw, h, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, Channel: true);
                var compression = new CompressionSection(area, 2 * p.Ix, iy, 2 * p.J, both.Cw)
                {
                    Elements =
                    [
                        new PlateElement("mesa", u.Bf, u.Tf, PlateGroup.AL4, 4),
                        new PlateElement("alma", h, welded ? 2 * u.Tw : u.Tw, PlateGroup.AA2, welded ? 1 : 2),
                    ],
                };
                return new((steel, _) => new(compression,
                    (lb, cb, m, _) => welded
                        ? Nbr8800Flexure.Resistance(both, steel, lb, cb, m)
                        : Twice(Nbr8800Flexure.Resistance(one, steel, lb, cb, m is { } x ? x / 2 : null), m),
                    m => Nbr8800FlexureShapes.MinorAxis(both, steel, moment: m),
                    new("nbr8800.cortante.alma", "Cortante nas almas", v => Nbr8800Flexure.Shear(both, steel, shear: v)),
                    new("nbr8800.cortante.mesas", "Cortante nas mesas", v => Nbr8800Shear.MinorAxis(both, steel, v)))
                { BuiltUp = BuiltUp(BuiltUpKind.TwoChannelsI, Math.Sqrt(Math.Min(p.Ix, p.Iy) / p.Area)) }, area);
            }

            case (CompositeArrangement.DoubleBox, TaperedChannelSection u) when connection == CompositeConnection.Welded && gap == 0:
            {
                // Dois U de abas para dentro, pontas soldadas: caixão soldado de largura 2·b_f (D.2.7).
                return Box(2 * u.Bf, u.D, u.Tf, u.Tw, 2 * p.Area);
            }

            case (CompositeArrangement.DoubleBox, TaperedChannelSection u) when connection == CompositeConnection.BattenPlates && gap > 0
                && Mm(nameof(CompositeData.BattenHeight)) > 0 && Mm(nameof(CompositeData.BattenThickness)) > 0:
            {
                // Dois U de abas para dentro afastados, com presilhas nas duas faces: como os dois I com presilhas, soma dos
                // dois U (cada um com metade do esforço e a sua FLT; em M_z, o pior sentido de cada U, D.2.8-d) e coluna com
                // enlace (5.3.6.4), com a distância entre os centros dos U (x̄ do catálogo medido do dorso da alma).
                var one = new ISection(u.D, u.Bf, u.Tf, u.Tw, u.D - 2 * u.Tf - 2 * u.RootRadius, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, Channel: true);
                var compression = new CompressionSection(section.Area, section.InertiaY, section.InertiaZ, 2 * p.J, 2 * (p.Cw ?? one.Cw))
                {
                    Elements = [new PlateElement("mesa", u.Bf, u.Tf, PlateGroup.AL4, 4), new PlateElement("alma", one.H, u.Tw, PlateGroup.AA2, 2)],
                };
                var battens = new Battens(2 * u.Bf + gap - 2 * p.CentroidX, spacing!.Value, Mm(nameof(CompositeData.BattenHeight)), Mm(nameof(CompositeData.BattenThickness)), p.Iy);
                return new((steel, _) => new(compression,
                    (lb, cb, m, _) => Twice(Nbr8800Flexure.Resistance(one, steel, lb, cb, m / 2), m),
                    m => Twice(new[] { false, true }.Select(w => Nbr8800FlexureShapes.MinorAxis(one, steel, w, m / 2)).MinBy(f => f.Resistance)!, m),
                    new("nbr8800.cortante.alma", "Cortante nas almas", v => TwiceShear(Nbr8800Flexure.Shear(one, steel, shear: v / 2), v)),
                    new("nbr8800.cortante.mesas", "Cortante nas mesas", v => TwiceShear(Nbr8800Shear.MinorAxis(one, steel, v / 2), v)))
                {
                    BuiltUp = BuiltUp(BuiltUpKind.Other, Math.Sqrt(Math.Min(p.Ix, p.Iy) / p.Area)),
                    Battens = battens,
                    Buckling = (l, n) => BattenedColumn(compression, steel, l, n, battens),
                }, section.Area);
            }

            case (CompositeArrangement.SidePlates, CatalogI i) when connection == CompositeConnection.Welded:
            {
                // Chapas laterais fechando as mesas: caixão com as chapas como almas; a alma do I fica de fora das
                // resistências à flexão (a favor da segurança).
                var tp = Mm(nameof(CompositeData.PlateThickness));
                return tp > 0 ? Box(i.Bf + 2 * tp, i.D, i.Tf, tp, section.Area) : null;
            }

            case (CompositeArrangement.FlangePlates, CatalogI i) when connection == CompositeConnection.Welded:
            {
                // Chapa soldada sobre a mesa: mesa equivalente de espessura t_f + t_p e largura que conserva a área.
                double bs = Mm(nameof(CompositeData.PlateWidth)), ts = Mm(nameof(CompositeData.PlateThickness));
                double bi = Mm(nameof(CompositeData.BottomPlateWidth)), ti = Mm(nameof(CompositeData.BottomPlateThickness));
                (double B, double T) Flange(double b, double t) => t > 0 ? ((i.Bf * i.Tf + b * t) / (i.Tf + t), i.Tf + t) : (i.Bf, i.Tf);
                return MonoI(section, i, p, Flange(bs, ts), Flange(bi, ti), i.D + ts + ti, [], null);
            }

            case (CompositeArrangement.CapChannel, CatalogI i) when profile.Shape == ProfileShape.ParallelFlangeI
                && r.Second is { } second && ProfileCatalogs.FindAll(second).FirstOrDefault(c => c.Shape is ProfileShape.TaperedFlangeChannel) is { } cap:
            {
                // U de capa (viga de rolamento): alma do U deitada sobre a mesa superior, abas para baixo. Como nas
                // platabandas, mesa superior equivalente de espessura t_f + t_w,U que conserva a área da mesa mais o U
                // (a inércia lateral fica um pouco abaixo da real, a favor da segurança). Em M_z resistem o I e o U
                // (eixo forte do U), com a FLM das mesas do I e das abas do U.
                double dc = cap["d"] * 1e-3, bc = cap["bf"] * 1e-3, twc = cap["tw"] * 1e-3, tfc = cap["tf"] * 1e-3;
                if (dc - 2 * tfc < i.Bf)
                    return null;
                var c = cap.Properties;
                var top = ((i.Bf * i.Tf + c.Area) / (i.Tf + twc), i.Tf + twc);
                var web = I(i, p);
                return MonoI(section, i, p, top, (i.Bf, i.Tf), i.D + twc,
                    [new PlateElement("abas do U", bc - twc, tfc, PlateGroup.AL4, 2)],
                    (steel, m) => Nbr8800FlexureShapes.CapChannelMinorAxis(web, c.Ix, c.Zx, dc, bc, tfc, steel, m));
            }

            case (CompositeArrangement.DoubleBox, CatalogI i) when profile.Shape == ProfileShape.ParallelFlangeI
                && (gap == 0 || connection == CompositeConnection.BattenPlates && Mm(nameof(CompositeData.BattenHeight)) > 0 && Mm(nameof(CompositeData.BattenThickness)) > 0):
            {
                // Dois I lado a lado: soma dos dois, cada um com metade do esforço e a sua FLT. A seção fechada pela solda
                // resistiria mais (a favor da segurança). Com presilhas, barra composta de 5.3.6 com K_i = 0,86.
                var one = I(i, p);
                var compression = new CompressionSection(section.Area, section.InertiaY, section.InertiaZ, 2 * p.J, 2 * one.Cw)
                {
                    Elements = [new PlateElement("mesa", i.Bf / 2, i.Tf, PlateGroup.AL4, 8), new PlateElement("alma", one.H, i.Tw, PlateGroup.AA2, 2)],
                };
                var battens = gap > 0 ? new Battens(i.Bf + gap, spacing!.Value, Mm(nameof(CompositeData.BattenHeight)), Mm(nameof(CompositeData.BattenThickness)), p.Iy) : null;
                return new((steel, _) => new(compression,
                    (lb, cb, m, _) => Twice(Nbr8800Flexure.Resistance(one, steel, lb, cb, m / 2), m),
                    m => Twice(Nbr8800FlexureShapes.MinorAxis(one, steel, moment: m / 2), m),
                    new("nbr8800.cortante.alma", "Cortante nas almas", v => TwiceShear(Nbr8800Flexure.Shear(one, steel, shear: v / 2), v)),
                    new("nbr8800.cortante.mesas", "Cortante nas mesas", v => TwiceShear(Nbr8800Shear.MinorAxis(one, steel, v / 2), v)))
                {
                    BuiltUp = BuiltUp(BuiltUpKind.Other, Math.Sqrt(Math.Min(p.Ix, p.Iy) / p.Area)),
                    // Afastados com presilhas: coluna com enlace (5.3.6.4) pelo modelo de cisalhamento de Timoshenko e Gere,
                    // com as presilhas nas duas faces (mesas de cima e de baixo) e a distância entre os eixos dos I.
                    Battens = battens,
                    Buckling = battens is not null ? (l, n) => BattenedColumn(compression, steel, l, n, battens) : null,
                }, section.Area);
            }

            case (CompositeArrangement.DoubleCross, CatalogI i) when profile.Shape == ProfileShape.ParallelFlangeI && connection == CompositeConnection.Welded:
            {
                // Cruz: em cada eixo resiste só o I com a alma no plano do momento (o girado fica de fora, a favor da
                // segurança). A compressão usa a seção inteira, com a flambagem por torção (5.3.5.2) pela J e C_w gravadas.
                var one = I(i, p);
                var compression = new CompressionSection(section.Area, section.InertiaY, section.InertiaZ, section.TorsionConstant,
                    section.WarpingConstant > 0 ? section.WarpingConstant : 2 * one.Cw)
                {
                    Elements =
                    [
                        new PlateElement("mesa", i.Bf / 2, i.Tf, PlateGroup.AL4, 8),
                        new PlateElement("alma", one.H, i.Tw, PlateGroup.AA2),
                        new PlateElement("alma do I girado", (one.H - i.Tw) / 2, i.Tw, PlateGroup.AA2, 2),
                    ],
                };
                return new((steel, _) => new(compression,
                    (lb, cb, m, _) => Nbr8800Flexure.Resistance(one, steel, lb, cb, m),
                    m => Nbr8800Flexure.Resistance(one, steel, 0, 1.0, m),
                    new("nbr8800.cortante.z", "Cortante na alma do I em pé", v => Nbr8800Flexure.Shear(one, steel, shear: v)),
                    new("nbr8800.cortante.y", "Cortante na alma do I girado", v => Nbr8800Flexure.Shear(one, steel, shear: v))), section.Area);
            }

            case (CompositeArrangement.Castellated or CompositeArrangement.Cellular, CatalogI i) when profile.Shape == ProfileShape.ParallelFlangeI:
            {
                // Passo e trecho reto do arquivo (mm; 0 = não informado). Sem eles: hexágono regular na castelada (60°,
                // a_0 = h_o/√3, passo 2·(a_0 + c)) e passo 1,25·D na celular. O corte é sempre a 60°.
                var ho = Mm(nameof(CompositeData.OpeningHeight));
                var hex = arrangement == CompositeArrangement.Castellated;
                var dg = hex ? i.D + ho / 2 : Mm(nameof(CompositeData.FinalDepth));
                if (ho <= 0 || dg <= ho)
                    return null;
                var (givenPitch, givenTop) = (Mm(nameof(CompositeData.OpeningPitch)), Mm(nameof(CompositeData.OpeningTopLength)));
                var c = ho / (2 * Math.Sqrt(3));
                var a0 = givenTop > 0 ? givenTop : ho / Math.Sqrt(3);
                var openingLength = hex ? a0 + 2 * c : ho;
                var pitch = givenPitch > 0 ? givenPitch : hex ? 2 * (a0 + c) : 1.25 * ho;
                if (pitch <= openingLength)
                    return null;
                var cs = hex
                    ? new CastellatedSection(dg, i.Bf, i.Tf, i.Tw, OpeningShape.Hexagonal, ho, openingLength, a0, pitch)
                    : new CastellatedSection(dg, i.Bf, i.Tf, i.Tw, OpeningShape.Circular, ho, ho, 0, pitch);
                var adopted = givenPitch > 0 && (!hex || givenTop > 0) ? null
                    : hex ? $"Castelada: {(givenTop > 0 ? "" : "trecho reto a_0 = h_o/√3 e ")}{(givenPitch > 0 ? "" : "passo 2·(a_0 + c) ")}adotados (hexágono de 60°), com h_o = {ho * 1e3:0} mm."
                    : $"Celular sem passo no arquivo: D = {ho * 1e3:0} mm e passo 1,25·D (montante de 0,25·D).";
                var net = cs.NetSection();
                var compression = new CompressionSection(net.Area, net.Ix, net.Iy, net.J, net.Cw)
                {
                    Elements = [new PlateElement("mesa", i.Bf / 2, i.Tf, PlateGroup.AL4, 4), new PlateElement("alma", net.H, i.Tw, PlateGroup.AA2)],
                };
                return new((steel, _) => new(compression,
                    (lb, cb, m, _) => CastellatedBeam.LateralTorsional(cs, steel, lb, cb, m),
                    m => Nbr8800FlexureShapes.MinorAxis(net, steel, moment: m),
                    new("nbr8800.cortante.alma", "Cortante no montante de alma", v => Nbr8800Flexure.Shear(net, steel, shear: v)),
                    new("nbr8800.cortante.mesas", "Cortante nas mesas", v => Nbr8800Shear.MinorAxis(net, steel, v))), net.Area)
                {
                    Openings = (steel, f) => CastellatedBeam.Check(cs, steel, new OpeningForces(f.My, f.Vz)).Trail,
                    OpeningsNote = adopted,
                };
            }

            default:
                return null;
        }

        static ISection I(CatalogI i, Reacao.Catalogs.Sections.SectionProperties p) => new(i.D, i.Bf, i.Tf, i.Tw, i.D - 2 * i.Tf - 2 * i.R, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx);

        // I monossimétrico de mesas equivalentes (platabandas, U de capa): FLT e FLM pela Tabela D.1 (D.2.8), compressão
        // com o centro de cisalhamento de 5.3.5.2 e, sem outra regra, M_z e cortante só no I.
        static Composite MonoI(Section section, CatalogI i, Reacao.Catalogs.Sections.SectionProperties p, (double B, double T) top, (double B, double T) bottom,
            double d, PlateElement[] extra, Func<CodeSteel, double?, FlexureResult>? minor, bool welded = false)
        {
            var sagging = new MonoISection(d, top.B, top.T, bottom.B, bottom.T, i.Tw);
            var hogging = new MonoISection(d, bottom.B, bottom.T, top.B, top.T, i.Tw);
            // Soldado de catálogo: alma entre as mesas reais e k_c nas mesas; M_z e cortante pela mesa menor (a favor da segurança).
            var web = welded
                ? new ISection(d, i.Bf, i.Tf, i.Tw, d - top.T - bottom.T, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, true)
                : I(i, p);
            PlateElement Flange(string name, double b, double t) => welded
                ? new PlateElement(name, b / 2, t, PlateGroup.AL5, 2, Kc: Nbr8800Compression.Kc(web.H, i.Tw))
                : new PlateElement(name, b / 2, t, PlateGroup.AL4, 2);
            double iTop = top.T * Math.Pow(top.B, 3) / 12, iBot = bottom.T * Math.Pow(bottom.B, 3) / 12;
            var h0 = d - top.T / 2 - bottom.T / 2;
            var shearCenter = bottom.T / 2 + h0 * iTop / (iTop + iBot);
            var y0 = shearCenter - sagging.Centroid;
            var compression = new CompressionSection(section.Area, section.InertiaY, section.InertiaZ, section.TorsionConstant,
                section.WarpingConstant > 0 ? section.WarpingConstant : h0 * h0 * iTop * iBot / (iTop + iBot),
                Math.Abs(y0) < 1e-9 ? SectionSymmetry.Double : SectionSymmetry.MonoY, 0, y0)
            {
                Elements =
                [
                    Flange("mesa superior", top.B, top.T),
                    Flange("mesa inferior", bottom.B, bottom.T),
                    new PlateElement("alma", web.H, i.Tw, PlateGroup.AA2),
                    .. extra,
                ],
            };
            return new((steel, _) => new(compression,
                (lb, cb, m, hog) => Nbr8800FlexureShapes.MonoSymmetricI(hog ? hogging : sagging, steel, lb, cb, m),
                m => minor is null ? Nbr8800FlexureShapes.MinorAxis(web, steel, moment: m) : minor(steel, m),
                new("nbr8800.cortante.alma", "Cortante na alma", v => Nbr8800Flexure.Shear(web, steel, shear: v)),
                new("nbr8800.cortante.mesas", "Cortante nas mesas", v => Nbr8800Shear.MinorAxis(web, steel, v))), section.Area);
        }

        static ShearResult TwiceShear(ShearResult one, double? shear)
        {
            one.Trail.Title += " (dois perfis, cada um com metade da força)";
            one.Trail.Value = 2 * one.Resistance;
            one.Trail.Verdict = shear is { } v ? Nbr8800.Verdict(v, 2 * one.Resistance) : null;
            return one with { Resistance = 2 * one.Resistance };
        }

        static Composite Box(double b, double h, double tf, double tw, double area)
        {
            var major = new BoxSection(b, h, tf, tw, false);
            var minor = new BoxSection(h, b, tw, tf, false);
            var compression = new CompressionSection(area, major.Ix, major.Iy, major.J, 0)
            {
                Elements =
                [
                    new PlateElement("mesa", major.FlangeFlat, tf, PlateGroup.AA2, 2),
                    new PlateElement("alma", major.WebFlat, tw, PlateGroup.AA2, 2),
                ],
            };
            return new((steel, _) => new(compression,
                (lb, cb, m, _) => Nbr8800FlexureShapes.Box(major, steel, lb, cb, m),
                m => Nbr8800FlexureShapes.Box(minor, steel, 0, 1.0, m),
                new("nbr8800.cortante.z", "Cortante nas almas", v => Nbr8800Shear.Box(major, steel, v)),
                new("nbr8800.cortante.y", "Cortante nas mesas", v => Nbr8800Shear.Box(minor, steel, v))), area);
        }

        static FlexureResult Twice(FlexureResult one, double? moment)
        {
            one.Trail.Title += " (dois perfis, cada um com metade do momento)";
            one.Trail.Value = 2 * one.Resistance;
            one.Trail.Verdict = moment is { } m ? Nbr8800.Verdict(m, 2 * one.Resistance) : null;
            return one with { Resistance = 2 * one.Resistance };
        }
    }

    /// <summary>Largura e espessura das mesas do perfil I, H ou U; nulo nos outros.</summary>
    private static (double Bf, double Tf)? FlangeOf(CatalogProfile profile) => profile.Section switch
    {
        CatalogI i when profile.Shape == ProfileShape.ParallelFlangeI => (i.Bf, i.Tf),
        TaperedISection t => (t.Bf, t.Tf),
        TaperedChannelSection u => (u.Bf, u.Tf),
        _ => null,
    };

    /// <summary>Distância entre os centros das mesas do perfil simples I, H ou U e se ele está deitado; nulo nos outros.</summary>
    private static (double H0, bool Lying)? FlangeOf(Section section) => section.Profile?.Arrangement is null && Profile(section) is var (p, _) && FlangeOf(p) is { } f
        ? ((p.Section switch { CatalogI i => i.D, TaperedISection t => t.D, TaperedChannelSection u => u.D, _ => 0 }) - f.Tf, section.AxisOnLocalY == SectionAxis.Y) : null;

    /// <summary>Monta as resistências da seção; nulo quando a fachada ainda não verifica a seção nessa disposição.</summary>
    private static Capacities? Build(CatalogProfile profile, ProfileFamily family, CodeSteel steel, bool lying, double length, double lyingCb)
    {
        var p = profile.Properties;
        switch (profile.Section)
        {
            case CatalogI or TaperedChannelSection or TaperedISection when profile.Shape is ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeChannel or ProfileShape.TaperedFlangeI:
            {
                var welded = family.Fabrication == Fabrication.Welded;
                var channel = profile.Section is TaperedChannelSection;
                var (d, bf, tf, tw, r) = profile.Section switch
                {
                    CatalogI i => (i.D, i.Bf, i.Tf, i.Tw, i.R),
                    TaperedChannelSection u => (u.D, u.Bf, u.Tf, u.Tw, u.RootRadius),
                    // I de mesas inclinadas (IPN): mesa com a espessura média, como nas tabelas dos fabricantes (Tf do catálogo).
                    TaperedISection t => (t.D, t.Bf, t.Tf, t.Tw, t.RootRadius),
                    _ => throw new InvalidOperationException(),
                };
                var s = new ISection(d, bf, tf, tw, d - 2 * tf - 2 * r, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, welded, channel);
                // U: simétrico em relação ao eixo x do perfil, com o centro de cisalhamento fora do centro geométrico (5.3.5.2).
                var x0 = (p.ShearCenterX ?? p.CentroidX) - p.CentroidX;
                var compression = new CompressionSection(p.Area, lying ? p.Iy : p.Ix, lying ? p.Ix : p.Iy, p.J, channel ? p.Cw ?? s.Cw : s.Cw,
                    !channel ? SectionSymmetry.Double : lying ? SectionSymmetry.MonoY : SectionSymmetry.MonoX, lying ? 0 : x0, lying ? x0 : 0)
                {
                    Elements = new[]
                    {
                        new PlateElement("mesa", channel ? bf : bf / 2, tf, welded ? PlateGroup.AL5 : PlateGroup.AL4, channel ? 2 : 4, Kc: welded ? Nbr8800Compression.Kc(s.H, tw) : null),
                        new PlateElement("alma", s.H, tw, PlateGroup.AA2),
                    },
                };
                // No U, o eixo de menor inércia vale o menor dos dois sentidos do momento (D.2.8-d).
                FlexureResult Weak(double? m) => channel
                    ? new[] { false, true }.Select(w => Nbr8800FlexureShapes.MinorAxis(s, steel, w, m)).MinBy(f => f.Resistance)!
                    : Nbr8800FlexureShapes.MinorAxis(s, steel, moment: m);
                if (lying)
                {
                    // Deitado: M_y flete o perfil em torno do eixo de menor inércia e M_z em torno do de maior inércia, com
                    // L_b do maior trecho entre os travamentos das duas faces (BucklingLengths.Lying) e C_b = 1 ou o informado.
                    return new(compression,
                        (_, _, m, _) => Weak(m),
                        m => Nbr8800Flexure.Resistance(s, steel, length, lyingCb, m),
                        new("nbr8800.cortante.mesas", "Cortante nas mesas", v => Nbr8800Shear.MinorAxis(s, steel, v)),
                        new("nbr8800.cortante.alma", "Cortante na alma", v => Nbr8800Flexure.Shear(s, steel, shear: v)));
                }

                return new(compression,
                    (lb, cb, m, _) => Nbr8800Flexure.Resistance(s, steel, lb, cb, m),
                    Weak,
                    new("nbr8800.cortante.alma", "Cortante na alma", v => Nbr8800Flexure.Shear(s, steel, shear: v)),
                    new("nbr8800.cortante.mesas", "Cortante nas mesas", v => Nbr8800Shear.MinorAxis(s, steel, v)));
            }

            case CatalogTee t:
            {
                // Mesa no +z local (perfil em pé): M_y < 0 comprime a ponta da alma (D.2.3). Deitado, M_y flete em torno do
                // eixo da alma e M_z em torno do eixo paralelo à mesa, com o L_b do deitado, C_b = 1 e o pior sentido do momento.
                var s = new TeeSection(t.D, t.Bf, t.Tf, t.Tw);
                var y0 = (p.ShearCenterY ?? t.D - t.Tf / 2) - p.CentroidY;
                var welded = family.Fabrication == Fabrication.Welded;
                var compression = new CompressionSection(p.Area, lying ? p.Iy : p.Ix, lying ? p.Ix : p.Iy, p.J, p.Cw ?? 0,
                    lying ? SectionSymmetry.MonoX : SectionSymmetry.MonoY, lying ? y0 : 0, lying ? 0 : y0)
                {
                    Elements =
                    [
                        new PlateElement("mesa", t.Bf / 2, t.Tf, welded ? PlateGroup.AL5 : PlateGroup.AL4, 2, Kc: welded ? Nbr8800Compression.Kc(t.D, t.Tw) : null),
                        new PlateElement("alma", t.D, t.Tw, PlateGroup.AL6),
                    ],
                };
                var web = new ShearCheck("nbr8800.cortante.alma", "Cortante na alma", v => Nbr8800Shear.Tee(s, steel, v));
                var flange = new ShearCheck("nbr8800.cortante.mesa", "Cortante na mesa", v => Nbr8800Shear.TeeFlange(s, steel, v));
                FlexureResult Weak(double? m) => Nbr8800FlexureShapes.TeeMinorAxis(s, steel, welded, m);
                if (lying)
                {
                    return new(compression,
                        (_, _, m, _) => Weak(m),
                        m => new[] { false, true }.Select(tip => Nbr8800FlexureShapes.Tee(s, steel, length, tip, m)).MinBy(f => f.Resistance)!,
                        flange, web);
                }

                return new(compression,
                    (lb, _, m, hogging) => Nbr8800FlexureShapes.Tee(s, steel, lb, hogging, m),
                    Weak, web, flange);
            }

            case RectangleSection bar when profile.Shape == ProfileShape.FlatBar:
            {
                // Barra chata em pé: a largura b do catálogo fica no z local (H da seção) e a espessura t no y (B). Sem
                // flambagem local (uma chapa de bordas livres flamba como a barra em torno do eixo fraco). Flexão em torno
                // do eixo forte com a FLT da Tabela D.1; em torno do fraco, M_pl (D.2.5). Deitada, M_y flete em torno do
                // eixo fraco e M_z em torno do forte, com o L_b do deitado e C_b = 1 ou o informado, como no I deitado.
                var (t, b) = (bar.B, bar.H);
                var compression = new CompressionSection(p.Area, lying ? p.Iy : p.Ix, lying ? p.Ix : p.Iy, p.J, 0);
                FlexureResult Strong(double lb, double cb, double? m) => Nbr8800FlexureShapes.SolidRectangle(t, b, steel, lb, cb, m);
                FlexureResult Weak(double? m) => Nbr8800FlexureShapes.SolidRectangle(b, t, steel, 0, 1.0, m);
                var alongB = new ShearCheck("nbr8800.cortante.b", "Cortante na direção da largura", v => Nbr8800Shear.SolidRectangle(b, t, steel, v));
                var alongT = new ShearCheck("nbr8800.cortante.t", "Cortante na direção da espessura", v => Nbr8800Shear.SolidRectangle(t, b, steel, v));
                return lying
                    ? new(compression, (_, _, m, _) => Weak(m), m => Strong(length, lyingCb, m), alongT, alongB)
                    : new(compression, (lb, cb, m, _) => Strong(lb, cb, m), Weak, alongB, alongT);
            }

            case RectangularTubeSection t:
            {
                // Em pé, a altura h do tubo fica no z local e M_y flete em torno do eixo x do perfil; deitado, b e h trocam.
                var (b, h, ix, iy) = lying ? (t.H, t.B, p.Iy, p.Ix) : (t.B, t.H, p.Ix, p.Iy);
                var radius = t.R > 0 ? t.R : (double?)null;
                var (zx, zy) = lying ? (p.Zy, p.Zx) : (p.Zx, p.Zy);
                var major = BoxSection.RectangularTube(b, h, t.T) with { CornerRadius = radius, Actual = (p.Area, ix, iy, p.J, zx) };
                var minor = BoxSection.RectangularTube(h, b, t.T) with { CornerRadius = radius, Actual = (p.Area, iy, ix, p.J, zy) };
                var compression = new CompressionSection(p.Area, ix, iy, p.J, 0)
                {
                    Elements = new[]
                    {
                        new PlateElement("parede b", major.FlangeFlat, t.T, PlateGroup.AA1, 2, TubeWall: true),
                        new PlateElement("parede h", major.WebFlat, t.T, PlateGroup.AA1, 2, TubeWall: true),
                    },
                };
                return new(compression,
                    (lb, cb, m, _) => Nbr8800FlexureShapes.Box(major, steel, lb, cb, m),
                    m => Nbr8800FlexureShapes.Box(minor, steel, 0, 1.0, m),
                    new("nbr8800.cortante.z", "Cortante nas paredes h", v => Nbr8800Shear.Box(major, steel, v)),
                    new("nbr8800.cortante.y", "Cortante nas paredes b", v => Nbr8800Shear.Box(minor, steel, v)));
            }

            case CircularTubeSection t:
            {
                if (t.D / t.T > 0.45 * steel.E / steel.Fy)
                    throw new NotSupportedException($"D/t = {t.D / t.T:0.#} acima de 0,45·E/f_y (5.3.4.3 e D.2.6).");
                var compression = new CompressionSection(p.Area, p.Ix, p.Iy, p.J, 0) { TubeDiameter = t.D, TubeThickness = t.T };
                FlexureResult Flexure(double? m) => Nbr8800FlexureShapes.CircularTube(t.D, t.T, steel, m);
                // Sem as seções (alveolar, presilhas), L_v é o comprimento da barra, o maior possível: a favor da segurança.
                ShearResult Shear(double? v) => Nbr8800Shear.CircularTube(t.D, t.T, length, steel, v);
                return new(compression, (_, _, m, _) => Flexure(m), Flexure,
                    new("nbr8800.cortante.z", "Cortante", Shear), new("nbr8800.cortante.y", "Cortante", Shear))
                {
                    ShearBySpan = (span, v) => Nbr8800Shear.CircularTube(t.D, t.T, span, steel, v),
                };
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// Flecha total nas combinações de serviço contra o limite da barra ou do grupo de flecha (NBR 8800, Anexo B). A
    /// flecha vem da fonte, já medida em relação à reta entre as pontas da barra ou do grupo.
    /// </summary>
    // A área de cisalhamento que a análise usou (ResultSet.Sheared): a da seção ou, no perfil simples de catálogo, a do
    // perfil. Seção sem catálogo ou composta: zero (a análise fica sem deformação por cortante).
    private static double ShearAreaZ(Section s)
    {
        if (s.ShearAreaZ > 0)
            return s.ShearAreaZ;
        if (s.Profile is not { Arrangement: null } r || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == r.Catalog) is not { } catalog
            || !catalog.TryFind(r.Designation, out var profile))
            return 0;
        var axis = s.AxisOnLocalY ?? (s.InertiaY >= s.InertiaZ ? SectionAxis.X : SectionAxis.Y);
        return Reacao.Catalogs.CoreAdapters.ToCoreSection(profile, axis == SectionAxis.Y ? Reacao.Catalogs.BendingAxis.Y : Reacao.Catalogs.BendingAxis.X, shearDeformation: true).ShearAreaZ;
    }

    private static IEnumerable<MemberCheck> Deflection(StructuralModel model, Member m, IDesignForces forces, DesignPiece? piece, (double Factor, double Ia, double Ief)? mixed = null)
    {
        var group = model.DeflectionGroupOf(m.Id);
        var design = model.EffectiveDesign(m);
        var limit = design.Deflection?.Total ?? group?.Limits.Total;
        var span = group is not null ? group.Members.Sum(id => model.Members.First(x => x.Id == id).Length) : piece?.Length ?? m.Length;
        var beamLength = span;
        // Balanço: L é o dobro do comprimento (Tabela B.1) e a flecha é a da ponta livre em relação à outra ponta.
        var overhang = forces.DeflectionSpanFactor(m.Id) > 1;
        span *= forces.DeflectionSpanFactor(m.Id);
        var where = (overhang ? " (balanço: ponta livre em relação à outra)" : string.Empty) + (group is not null ? $" do grupo \"{group.Name}\"" : piece is not null ? $" da peça \"{piece.Name}\"" : string.Empty);
        var service = forces.Combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToList();
        // Viga de rolamento (Tabela B.1): com o limite horizontal no critério, a flecha se separa nos eixos locais, z contra
        // o limite total (vertical) e y contra L/n_h (horizontal).
        var options = model.EffectiveDesignOptions(m);
        var lateral = options.TryGetValue(DeflectionKeys.HorizontalRatio, out var hv) && double.TryParse(hv, NumberStyles.Float, CultureInfo.InvariantCulture, out var nh) && nh > 0 ? nh : (double?)null;
        var split = lateral is not null && service.Any(c => forces.DeflectionLocal(m.Id, c) is not null);
        var reference = Nbr8800.Ref("Anexo B", "Tabela B.1");

        MemberCheck? Make(string id, string title, Func<string, double?> read, double allowed, string symbol, string meaning, bool scaled)
        {
            var worst = service.Select(c => (Name: c, D: read(c))).Where(t => t.D is not null).DefaultIfEmpty().MaxBy(t => Math.Abs(t.D ?? 0));
            if (worst.D is not { } d)
                return null;
            // A análise já usa I_ef na viga mista: volta à flecha do perfil sozinho antes de passar para I_ef,ℓ.
            var composite = scaled ? mixed : null;
            var ratio = scaled ? forces.CompositeStiffness(m.Id) : 1;
            // A laje só enrijece a vertical: a horizontal (vento na viga de fachada) fica com o I_y do perfil.
            var side = 0.0;
            if (scaled && !split && Math.Abs(ratio * (composite?.Factor ?? 1) - 1) > 1e-9)
            {
                (string Name, double Z, double Y) Parted(string c) => forces.DeflectionLocal(m.Id, c) is { } l ? (c, Math.Abs(l.Z), Math.Abs(l.Y)) : (c, Math.Abs(read(c) ?? 0), 0);
                var k = ratio * (composite?.Factor ?? 1);
                var parted = service.Select(Parted).MaxBy(t => double.Hypot(t.Z * k, t.Y));
                if (parted.Y > 1e-5)
                    (worst.Name, d, side) = parted;
            }

            // A parcela de cortante (Timoshenko, alma do perfil) não muda com a laje: só a de flexão volta ao perfil e passa a
            // I_ef,ℓ. Separação pela viga biapoiada com carga distribuída, δ_v/δ_f = 9,6·E·I/(G·A_v·L²) (Timoshenko e Gere,
            // Mecânica dos Materiais, deflexão por cisalhamento): 5qL⁴/384EI contra qL²/8GA_v. Com carga concentrada ou viga
            // contínua a parcela real de cortante é maior, e a separação fica a favor da segurança; no balanço, menor: fica sem.
            var shear = 0.0;
            if (composite is not null && !overhang && ShearAreaZ(m.Section) is > 0 and var av && m.Material.ShearModulus > 0 && beamLength > 0)
            {
                var rho = 9.6 * m.Material.ElasticModulus * composite.Value.Ia * ratio / (m.Material.ShearModulus * av * beamLength * beamLength);
                shear = d * rho / (1 + rho);
            }
            d = (d - shear) * ratio;
            var steelOnly = d + shear;
            d = double.Hypot(d * (composite?.Factor ?? 1) + shear, side);
            var trail = new CalcStep
            {
                Id = id,
                Title = title,
                Formula = composite is null ? $"{symbol} ≤ δ_lim, δ_lim = min(L/n; δ_abs)"
                    : shear > 0 ? (side > 0 ? $"{symbol} = √(((δ_a − δ_v)·I_a/I_ef,ℓ + δ_v)² + δ_h²) ≤ δ_lim, δ_lim = min(L/n; δ_abs)" : $"{symbol} = (δ_a − δ_v)·I_a/I_ef,ℓ + δ_v ≤ δ_lim, δ_lim = min(L/n; δ_abs)")
                    : side > 0 ? $"{symbol} = √((δ_a·I_a/I_ef,ℓ)² + δ_h²) ≤ δ_lim, δ_lim = min(L/n; δ_abs)" : $"{symbol} = δ_a·I_a/I_ef,ℓ ≤ δ_lim, δ_lim = min(L/n; δ_abs)",
                Symbols = new[]
                {
                    new TrailSymbol(symbol, Math.Abs(d), "m", (composite is null ? meaning : "flecha da viga mista") + where),
                    new TrailSymbol("L", span, "m", overhang ? "vão: dobro do comprimento do balanço" : group is not null ? "vão do grupo de flecha" : piece is not null ? "vão da peça" : "comprimento da barra"),
                    new TrailSymbol("δ_lim", allowed, "m", "flecha limite"),
                }.Concat(composite is { } x
                    ? new[] { new TrailSymbol("δ_a", Math.Abs(steelOnly), "m", "flecha com o perfil sozinho (a do modelo, com a parcela de flexão vezes o I_ef/I_a usado na análise)"), new TrailSymbol("I_a", x.Ia, "m⁴", "perfil"), new TrailSymbol("I_ef,ℓ", x.Ief, "m⁴", "inércia efetiva de longa duração (L.5.2.2)") }
                    : []).Concat(shear > 0 ? [new TrailSymbol("δ_v", Math.Abs(shear), "m", "parcela de cortante da alma, que a laje não muda (viga biapoiada com carga distribuída)")] : [])
                    .Concat(side > 0 ? [new TrailSymbol("δ_h", side, "m", "flecha horizontal, só com o perfil")] : []).ToArray(),
                Value = Math.Abs(d),
                Unit = "m",
                Norm = reference,
                Verdict = new TrailVerdict(Math.Abs(d) <= allowed, Math.Abs(d) / allowed),
            };
            return new MemberCheck(id, title, reference, worst.Name, m.Length / 2, Math.Abs(d) / allowed, trail);
        }

        if (limit?.Allowed(span) is { } allowed
            && (split
                ? Make("nbr8800.flecha.total", "Flecha vertical", c => forces.DeflectionLocal(m.Id, c)?.Z, allowed, "δ_v", "flecha no eixo local z, em relação à reta entre as pontas", true)
                : Make("nbr8800.flecha.total", "Flecha total", c => forces.Deflection(m.Id, c), allowed, "δ", "flecha em relação à reta entre as pontas", true)) is { } total)
            yield return total;
        if (split && Make("nbr8800.flecha.horizontal", "Flecha horizontal", c => forces.DeflectionLocal(m.Id, c)?.Y, span / lateral!.Value, "δ_h", "flecha no eixo local y, em relação à reta entre as pontas", false) is { } horizontal)
            yield return horizontal;
    }

    /// <summary>
    /// Fadiga do metal-base (Anexo H) com a categoria, os ciclos e os grupos de cargas alternativas do critério. Os casos
    /// de cada grupo (posições da ponte) entram com ψ_1 = 1 (H.6.1), um de cada vez: a faixa num canto da seção é o maior
    /// σ menos o menor entre os casos e o estado sem eles (zero), com σ = N/A ± M_x/W_x ± M_y/W_y (H.7.3), amostrada em L/20.
    /// A tensão máxima, com os casos permanentes somados ao alternativo, não passa de 0,66·f_y (H.6.2).
    /// Nula sem as chaves ou sem os esforços dos casos.
    /// </summary>
    private static bool CranePositions(LoadGroup g, Member m) =>
        g.Relation == LoadGroupRelation.Alternative && !g.IsArrangement && g.Cases.Any(c => c.PointLoads.Any(l => l.Member.Id == m.Id));

    private static MemberCheck? Fatigue(StructuralModel model, Member m, IDesignForces forces, double length)
    {
        var options = model.EffectiveDesignOptions(m);
        if (!options.TryGetValue(FatigueKeys.Category, out var cat) || string.IsNullOrWhiteSpace(cat)
            || !options.TryGetValue(FatigueKeys.Cycles, out var cy) || !double.TryParse(cy, NumberStyles.Float, CultureInfo.InvariantCulture, out var cycles) || cycles <= 0)
            return null;
        var gs = options.GetValueOrDefault(FatigueKeys.LoadGroups) ?? string.Empty;
        FatigueCategory? category = cat.Trim().ToUpperInvariant() switch
        {
            "A" => FatigueCategory.A, "B" => FatigueCategory.B, "B'" => FatigueCategory.BPrime, "C" => FatigueCategory.C,
            "D" => FatigueCategory.D, "E" => FatigueCategory.E, "E'" => FatigueCategory.EPrime, _ => null,
        };
        var names = gs.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Sem grupos no critério, as posições da ponte que carregam a barra.
        var cases = model.LoadGroups.Where(g => names.Length == 0 ? CranePositions(g, m) : names.Contains(g.Name, StringComparer.OrdinalIgnoreCase)).SelectMany(g => g.Cases).Select(c => c.Name).Distinct().ToList();
        if (category is not { } c || cases.Count == 0 || Profile(m.Section) is not var (profile, _) || SteelGrades.Of(m.Material) is not { } grade
            || profile.Properties is not { Area: > 0, Wx: > 0, Wy: > 0 } p)
            return null;
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y;
        var permanent = model.LoadCases.Where(l => l.Nature == LoadNature.Permanent && !cases.Contains(l.Name)).Select(l => l.Name).ToList();
        var (worst, at, x0) = (0.0, string.Empty, 0.0);
        var (peak, peakAt, xp) = (0.0, string.Empty, 0.0);
        for (var i = 0; i <= 20; i++)
        {
            var x = length * i / 20;
            var states = cases.Select(n => (Name: n, F: forces.CaseForcesAt(m.Id, n, x))).Where(t => t.F is not null).ToList();
            if (states.Count == 0)
                continue;
            var dead = permanent.Select(n => forces.CaseForcesAt(m.Id, n, x)).OfType<SectionForces>().ToList();
            foreach (var (sx, sy) in new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) })
            {
                double Sigma(SectionForces f) => f.N / p.Area + sx * (lying ? f.Mz : f.My) / p.Wx + sy * (lying ? f.My : f.Mz) / p.Wy;
                var sigmas = states.Select(t => (t.Name, S: Sigma(t.F!))).ToList();
                var hi = sigmas.MaxBy(t => t.S);
                var range = Math.Max(0, hi.S) - Math.Min(0, sigmas.Min(t => t.S));
                if (range > worst)
                    (worst, at, x0) = (range, hi.Name, x);
                var g = dead.Sum(Sigma);
                var top = sigmas.Append((Name: string.Empty, S: 0.0)).MaxBy(t => Math.Abs(g + t.S));
                if (Math.Abs(g + top.S) > peak)
                    (peak, peakAt, xp) = (Math.Abs(g + top.S), top.Name, x);
            }
        }

        if (at.Length == 0)
            return null;
        var step = Nbr8800Fatigue.Check(worst, c, cycles, new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus), peak);
        step.Comment = $"Faixa no canto mais solicitado da seção, entre {cases.Count} casos alternativos ({string.Join(", ", names)}) e o estado sem eles; ψ_1 = 1 (H.6.1). "
            + string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"Tensão máxima com as ações permanentes: {peak / 1000:0.0} MPa em x = {xp:0.00} m{(peakAt.Length > 0 ? $" ({peakAt})" : "")}, de {0.66 * grade.Fy / 1000:0.0} MPa (0,66·f_y, H.6.2).");
        return new MemberCheck("nbr8800.fadiga", step.Title, step.Norm!, at, x0, step.Verdict!.Utilization, step);
    }

    /// <summary>Perfil formado a frio pela NBR 14762 (<see cref="ColdFormedMemberDesigner"/>); U, Z, cartola e cantoneira simples em pé.</summary>
    private static MemberCheckResult ColdFormed(Member m, CatalogProfile profile, Reacao.Catalogs.Materials.SteelGrade grade, MemberDesign design, IReadOnlyDictionary<string, string> options, IDesignForces forces, IReadOnlyList<string> combinations, double length, DesignPiece? piece,
        Func<bool, string, double?>? interiorReaction = null, INetSections? net = null)
    {
        double? bearing = null;
        if (options.TryGetValue(ColdFormedKeys.BearingLength, out var bl) && !string.IsNullOrWhiteSpace(bl))
        {
            if (!double.TryParse(bl, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var c) || c < 0)
                return Refuse(m, SteelDesignCode.Nbr14762, "CRITERIO_INVALIDO", $"\"{ColdFormedKeys.BearingLength}\" deve ser um número não negativo, não \"{bl}\".");
            bearing = c > 0 ? c : null;
        }

        var panel = options.TryGetValue(ColdFormedKeys.PanelOnTensionFlange, out var pt) && bool.TryParse(pt, out var pv) && pv;
        if (profile.Section is not Reacao.Catalogs.Sections.ColdFormedSectionBase cf || m.Section.Profile?.Arrangement is not null && !TwinChannels(m.Section)
            || ColdFormedMemberDesigner.ShapeOf(cf, profile.Properties) is not { } shape)
            return Refuse(m, SteelDesignCode.Nbr14762, "NBR14762_SECAO_PENDENTE", $"Perfil \"{profile.Designation}\": a fachada verifica pela NBR 14762 o U simples, o U enrijecido, o Z simples, o Z enrijecido, a cartola e a cantoneira simples, isolados, e dois U iguais em I ou em caixão, por enquanto.");
        var all = StationsOf(forces, m.Id, combinations);
        if (all.All(t => t.F.IsZero))
            return Refuse(m, SteelDesignCode.Nbr14762, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas (ausentes ou todos nulos, como no tirante desligado na compressão).");
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        // Dois U iguais: metade dos esforços em cada peça, com as resistências da seção da peça. Soldados em toda a barra, a
        // flambagem global e a FLT são as da seção composta (metade por peça); com presilhas ou solda descontínua, as da
        // peça sozinha, a favor da segurança.
        SectionForces Share(SectionForces f) => Pieces(m.Section) is var n && n == 1 ? f : new(f.X, f.N / n, f.Vy / n, f.Vz / n, f.T / n, f.My / n, f.Mz / n);
        if (TwinChannels(m.Section))
        {
            all = all.Select(t => (t.Combination, Share(t.F))).ToList();
            var together = m.Section.Profile!.Connection is nameof(CompositeConnection.Welded) or nameof(CompositeConnection.ContinuousPlates);
            if (together)
            {
                var (ix, iy) = m.Section.AxisOnLocalY == SectionAxis.Y ? (m.Section.InertiaZ, m.Section.InertiaY) : (m.Section.InertiaY, m.Section.InertiaZ);
                shape = shape with { Global = new(m.Section.Area / 2, ix / 2, iy / 2, m.Section.TorsionConstant / 2, m.Section.WarpingConstant / 2), Closed = m.Section.Profile.Arrangement == nameof(CompositeArrangement.DoubleBox) };
            }

            notes.Add(new(CriteriaIssueKind.Note, "NBR14762_DOIS_U", "Dois U iguais: cada peça verificada com metade dos esforços; "
                + (together ? shape.Closed ? "flambagem global e FLT pela seção fechada, local pela peça; sem modo distorcional, porque a solda contínua prende os enrijecedores um no outro." : "flambagem global e FLT pela seção composta soldada, local e distorcional pela peça." : "ligação descontínua: flambagem e FLT da peça sozinha, sem o trabalho conjunto, a favor da segurança.")
                + " Os valores solicitantes e resistentes são os de uma peça."));
        }

        if (m.Section.AxisOnLocalY == SectionAxis.Y)
        {
            // Perfil deitado: os eixos do perfil trocam com os locais (M_y local fletindo em torno do y do perfil e
            // vice-versa), e o K·L também. O sinal do M_z local não diz qual lado do perfil comprime, então cada seção entra
            // com os dois sinais do momento em x do perfil; FLT com o maior trecho destravado das duas faces e C_b = 1 (ou o
            // informado), como no I deitado.
            all = all.SelectMany(t =>
            {
                var f = t.F with { My = t.F.Mz, Mz = t.F.My, Vy = t.F.Vz, Vz = t.F.Vy };
                return f.My == 0 ? new[] { (t.Combination, f) } : [(t.Combination, f), (t.Combination, f with { My = -f.My })];
            }).ToList();
            var lyingLb = BucklingLengths.Lying(design, length);
            var lying = new FlangeBracing { UnbracedLength = lyingLb };
            design = design with { BucklingY = design.BucklingZ, BucklingZ = design.BucklingY ?? new BucklingAxis(), LateralBuckling = new() { Top = lying, Bottom = lying, Cb = design.LateralBuckling?.Cb } };
            notes.Add(new(CriteriaIssueKind.Note, "PERFIL_DEITADO_LB", LyingNote("flexão em torno do eixo x do perfil (M_z local) nos dois sentidos", lyingLb, design)));
        }
        var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
        double? Ratio(string key)
        {
            if (!options.TryGetValue(key, out var t) || string.IsNullOrWhiteSpace(t))
                return null;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is > 0 and <= 1)
                return v;
            notes.Add(new(CriteriaIssueKind.Error, "CRITERIO_INVALIDO", $"\"{key}\" deve ser um número maior que 0 e até 1, não \"{t}\"."));
            return null;
        }
        // Furos das ligações das pontas (9.6.2): com as duas no modelo vale a pior; com uma só, o critério dá a outra.
        var (netRatio, netCt) = (Ratio(TensionKeys.NetRatio), Ratio(TensionKeys.Ct));
        string? netSource = null;
        NetSectionData?[] data = net is null || TwinChannels(m.Section) ? [null, null] : [net.At(m.Id, true), net.At(m.Id, false)];
        var ends = data.OfType<NetSectionData>()
                .Select(d => d.ColdFormed(profile.Properties.Area, shape.T, shape.Name == "cantoneira dobrada")).ToList();
        if (ends.Count == 2 || ends.Count == 1 && (netRatio ?? netCt) is not null)
        {
            var known = ends.MinBy(e => e.An * e.Ct);
            var ag = profile.Properties.Area;
            if (ends.Count == 1 && (netRatio ?? 1) * (netCt ?? 1) * ag < known.An * known.Ct)
                known = ((netRatio ?? 1) * ag, netCt ?? 1);
            (netRatio, netCt) = (known.An / ag, known.Ct);
            netSource = ends.Count == 2 ? "da ligação do modelo, na pior ponta" : "da pior ponta (ligação do modelo numa, critério da barra na outra)";
        }

        try
        {
            ColdFormedMemberDesigner.Check(shape, profile.Properties, steel, design, length, all,
                (id, title, reference, at, trail) => checks.Add(new MemberCheck(id, title, trail.Norm ?? reference, at.C, at.F.X, trail.Verdict?.Utilization ?? 0.0, trail)),
                notes,
                bearing,
                // Deitado, a mesa de cima não é a da telha: o Anexo F só no perfil em pé.
                panel && m.Section.AxisOnLocalY != SectionAxis.Y,
                // C_b pelo diagrama só no perfil em pé, em x da peça quando a barra faz parte de uma.
                m.Section.AxisOnLocalY == SectionAxis.Y ? null
                    : (c, x) => (piece is null ? forces.ForcesAt(m.Id, c, x) : piece.At(x) is { } q ? forces.ForcesAt(q.Id, c, q.X) : null) is { } f ? Share(f) : null,
                piece is null ? null : piece.ToPiece,
                m.Length,
                interiorReaction,
                netRatio,
                netCt,
                netSource,
                UpsideDown(m),
                // Ponta sem furo nem solda (a barra segue reta pelo nó); a desconhecida conta como ligada.
                (data[0] is not { Plain: true }, data[1] is not { Plain: true }));
        }
        catch (ArgumentOutOfRangeException e)
        {
            // Proporções fora das Tabelas 9 ou 12: a norma pede a Tabela 10 ou análise de estabilidade.
            return Refuse(m, SteelDesignCode.Nbr14762, "FORA_DO_ALCANCE_DA_NORMA", $"Perfil \"{profile.Designation}\" ({shape.Name}): {e.Message.Split(" (Parameter")[0]}");
        }
        return new MemberCheckResult(m.Id, SteelDesignCode.Nbr14762, checks, notes);
    }

    /// <summary>
    /// Tração (5.2.2) com a área líquida efetiva da pior ponta pelos furos da ligação (5.2.4 e 5.2.5). Sem ligação
    /// conhecida nas duas pontas, A_n = A_g e C_t = 1, com a nota TRACAO_SEM_FUROS.
    /// </summary>
    private static TensionResult Tension(Member m, double ag, INetSections? net, CodeSteel steel, double force, List<CriteriaIssue> notes, IReadOnlyDictionary<string, string> options)
    {
        var ends = net is null ? [] : new[] { net.At(m.Id, true), net.At(m.Id, false) }.OfType<NetSectionData>().ToList();
        double? Given(string key)
        {
            if (!options.TryGetValue(key, out var t) || string.IsNullOrWhiteSpace(t))
                return null;
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v is > 0 and <= 1)
                return v;
            notes.Add(new(CriteriaIssueKind.Error, "CRITERIO_INVALIDO", $"\"{key}\" deve ser um número maior que 0 e até 1, não \"{t}\"."));
            return null;
        }

        var givenRatio = Given(TensionKeys.NetRatio);
        var givenCt = Given(TensionKeys.Ct);
        var given = (givenRatio ?? givenCt) is not null;
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        if (ends.Count == 0 && given)
        {
            // Ligação fora do modelo, mas informada no critério: vale o que o usuário deu; o que faltar fica em 1.
            notes.Add(new(CriteriaIssueKind.Note, "TRACAO_PELO_CRITERIO",
                string.Create(pt, $"Tração com A_n/A_g = {givenRatio ?? 1:0.###} e C_t = {givenCt ?? 1:0.###} do critério da barra (ligação fora do modelo)."), Nbr8800.Ref("5.2.5")));
            return Nbr8800Tension.Resistance(ag, (givenRatio ?? 1) * ag, givenCt ?? 1, steel, force);
        }

        if (ends.Count == 0)
        {
            var gross = Nbr8800Tension.Resistance(ag, ag, 1.0, steel, force);
            // Abaixo de 5% do escoamento da seção bruta, a ruptura só governaria com A_e abaixo de uns 5% de A_g (f_y/f_u até 0,8 e
            // γ_a2/γ_a1 = 1,23), que nenhuma ligação real dá: os furos não precisam ficar pendentes.
            notes.Add(Math.Abs(force) < NegligibleAxial * gross.Yield
                ? new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS_DESPREZIVEL", "Tração abaixo de 5% do escoamento da seção bruta: os furos das ligações não foram conferidos, mas não governam.", Nbr8800.Ref("5.2.4"))
                : new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS", "Tração com área líquida igual à bruta e C_t = 1 (ligações não informadas).", Nbr8800.Ref("5.2.4")));
            return gross;
        }

        var known = ends.Select(d => (An: d.NetArea(ag), Ct: d.Ct(ag))).MinBy(e => e.An * e.Ct);
        // A ligação do modelo vence o critério digitado; se os dois divergem, um deles está errado e o usuário precisa saber.
        // Com uma ponta só no modelo, o critério vale para a outra e não há com o que comparar.
        if (ends.Count == 2 && ((givenRatio is { } gr && Math.Abs(gr - known.An / ag) > 0.02) || (givenCt is { } gc && Math.Abs(gc - known.Ct) > 0.02)))
            notes.Add(new(CriteriaIssueKind.Note, "TRACAO_CRITERIO_DIVERGE",
                string.Create(pt, $"A ligação do modelo dá A_n/A_g = {known.An / ag:0.###} e C_t = {known.Ct:0.###}, diferentes do critério da barra (A_n/A_g = {givenRatio?.ToString("0.###", pt) ?? "vazio"}, C_t = {givenCt?.ToString("0.###", pt) ?? "vazio"}). Vale a ligação; confira qual está certa."),
                Nbr8800.Ref("5.2.5")));
        var (an, ct) = known;
        if (ends.Count == 1)
        {
            // A ponta sem ligação no modelo pode ser a pior (achado da varredura com ligações geradas, 25/12): sem o critério,
            // fica a pendência; com ele, a pior das duas pontas.
            if (given && (givenRatio ?? 1) * (givenCt ?? 1) * ag < an * ct)
                (an, ct) = ((givenRatio ?? 1) * ag, givenCt ?? 1);
            notes.Add(given
                ? new(CriteriaIssueKind.Note, "TRACAO_PELO_CRITERIO", string.Create(pt, $"Uma ponta sem ligação no modelo: nela valem A_n/A_g = {givenRatio ?? 1:0.###} e C_t = {givenCt ?? 1:0.###} do critério da barra, e a tração usa a pior das duas pontas."), Nbr8800.Ref("5.2.5"))
                : new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS", "Tração pela ligação de uma ponta só: a outra ponta não tem ligação no modelo e ficou com área líquida igual à bruta e C_t = 1.", Nbr8800.Ref("5.2.4")));
        }

        return Nbr8800Tension.Resistance(ag, Math.Max(an, 1e-9), Math.Max(ct, 1e-9), steel, force); // linha que come a seção inteira reprova, sem exceção
    }

    /// <summary>
    /// Ponta sem ligação no modelo onde a barra continua reta, com a mesma seção, na barra seguinte (perna de torre, banzo
    /// dividido nos nós): não há furo ali, então A_n = A_g e C_t = 1 sem pendência. Nas demais pontas sem ligação o resultado
    /// continua nulo (ponta desconhecida, que pode ser a pior).
    /// </summary>
    private sealed class ContinuousEnds(StructuralModel model, INetSections inner) : INetSections, IFlangeBraces, IFlangeHoles
    {
        public IReadOnlyList<(double X, bool Positive, double Holes)> FlangeHoles(int member) => inner is IFlangeHoles fh ? fh.FlangeHoles(member) : [];

        private static readonly NetSectionData Plain = new(0, []);

        public NetSectionData? At(int member, bool atStart)
        {
            if (inner.At(member, atStart) is { } data)
                return data;
            var m = model.Members.FirstOrDefault(x => x.Id == member);
            if (m is null)
                return null;
            var (node, other) = atStart ? (m.Start, m.End) : (m.End, m.Start);
            // Ponta livre de balanço (sem barra, apoio nem ligação no nó, com a outra ponta presa): nada passa por ela, sem furos.
            bool Bare(Node n) => !model.Members.Any(x => x.Id != member && (x.Start.Id == n.Id || x.End.Id == n.Id))
                && !model.Supports.Any(s => s.Node.Id == n.Id) && !model.Connections.Any(c => c.Node == n.Id);
            if (Bare(node) && !Bare(other))
                return Plain;
            var away = Direction(other, node);
            return model.Members.Any(x => x.Id != member && x.Section.Name == m.Section.Name
                && (x.Start.Id == node.Id ? Direction(x.End, node) : x.End.Id == node.Id ? Direction(x.Start, node) : (0.0, 0.0, 0.0)) is var d
                && away.Item1 * d.Item1 + away.Item2 * d.Item2 + away.Item3 * d.Item3 < -0.999) ? Plain : null;
        }

        public IReadOnlyList<double> BottomBraces(int member) => inner is IFlangeBraces fb ? fb.BottomBraces(member) : [];

        public IReadOnlyList<double> TopBraces(int member) => inner is IFlangeBraces fb ? fb.TopBraces(member) : [];

        private static (double, double, double) Direction(Node to, Node from)
        {
            var (x, y, z) = (to.X - from.X, to.Y - from.Y, to.Z - from.Z);
            var l = Math.Sqrt(x * x + y * y + z * z);
            return l > 0 ? (x / l, y / l, z / l) : (0, 0, 0);
        }
    }

    private static string LyingNote(string bending, double lb, MemberDesign design) =>
        $"Perfil deitado: {bending}, com L_b = {lb.ToString("0.###", CultureInfo.InvariantCulture)} m (maior trecho entre travamentos das duas faces) e C_b = {(design.LateralBuckling?.Cb is { } cb ? cb.ToString("0.###", CultureInfo.InvariantCulture) : "1")}.";

    /// <summary>
    /// Correntes das ligações nos nós de dentro da peça da terça, sem travamento da mesa superior informado: travam a mesa
    /// superior, e com isso K·L do eixo fraco (decisão do João, 22/12/2026) e L_b na gravidade. Na sucção a mesa comprimida
    /// é a de baixo, que elas não travam.
    /// </summary>
    private static List<double> SagRods(MemberDesign design, DesignPiece? piece, INetSections? net, double length) =>
        design.Role == MemberRole.Purlin && design.LateralBuckling?.Top is null && design.BucklingZ is null && net is IFlangeBraces fb && piece is not null
            ? piece.Parts.SelectMany(p => fb.TopBraces(p.Id).Select(x => p.Offset + (p.Reversed ? p.Length - x : x)))
                .Where(x => x > 1e-6 && x < length - 1e-6).Select(x => Math.Round(x, 6)).Distinct().Order().ToList()
            : [];

    /// <summary>
    /// Barra girada com o z local para baixo (terça que abre para o outro lado): a gravidade dá M_y &lt; 0, e a mesa de cima
    /// (<see cref="LateralBuckling.Top"/>, telha, correntes) é a do z local negativo. Com o z local perto da horizontal
    /// (longarina, pilar, até uns 6°), não há mesa de cima e vale o eixo local.
    /// </summary>
    public static bool UpsideDown(Member m) => m.LocalAxes()[2, 2] < -0.1;

    private static CriteriaIssue PieceNote(DesignPiece piece) =>
        new(CriteriaIssueKind.Note, "PECA", $"Barra da peça \"{piece.Name}\": K·L, L_b padrão e vão da flecha pelo comprimento da peça, L = {piece.Length.ToString("0.###", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} m.");

    private static MemberCheckResult WithPiece(MemberCheckResult result, DesignPiece? piece) =>
        piece is null || result.Code is null ? result : result with { Notes = result.Notes.Prepend(PieceNote(piece)).ToList() };

    private static CriteriaIssue ByName(CatalogProfile profile) =>
        new(CriteriaIssueKind.Note, "PERFIL_PELO_NOME", $"Seção sem referência ao catálogo: usado o perfil \"{profile.Designation}\" ({profile.Family}), de mesmo nome e mesma área.");

    /// <summary>
    /// Barra redonda (linha de corrente, tirante): só tração. Esbeltez da barra tracionada com r = d/4 (5.2.8.1, dispensada
    /// na barra pré-tensionada), escoamento da seção bruta (5.2.2) e a parte rosqueada como barra redonda rosqueada
    /// (6.3.3.1: 0,75·A_b·f_u/γ_a2, limitada a A_b·f_y/γ_a1). Compressão, momento ou cortante voltam como erro: a barra
    /// redonda esbelta não é verificada à compressão pela fachada.
    /// </summary>
    private static MemberCheckResult RoundBar(Member m, CatalogProfile profile, CodeSteel steel, MemberDesign design, IDesignForces forces, IReadOnlyList<string> combinations, double length, IReadOnlyDictionary<string, string> options)
    {
        if (combinations.Count == 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_COMBINACAO_ULTIMA", "Não há combinações últimas nos resultados.");
        var all = StationsOf(forces, m.Id, combinations);
        if (all.All(t => t.F.IsZero))
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas (ausentes ou todos nulos, como no tirante desligado na compressão).");
        // Na barra só de tração (corrente gerada) o N < 0 já veio zerado, e o peso próprio no vão dá M e V pequenos: a
        // flexão entra na interação com a tração; o cortante do peso próprio é desprezado.
        var tensionOnly = m.AxialLimit == AxialLimit.TensionOnly;
        if (all.Any(t => t.F.N < 0 || (!tensionOnly && (t.F.My != 0 || t.F.Mz != 0 || t.F.Vy != 0 || t.F.Vz != 0)) || t.F.T != 0))
            return Refuse(m, SteelDesignCode.Nbr8800, "BARRA_REDONDA_SO_TRACAO", $"Barra redonda \"{profile.Designation}\" com compressão, flexão ou cortante: a fachada verifica a barra redonda só à tração (marque a barra como só de tração).");

        var area = profile.Properties.Area;
        var d = Math.Sqrt(4 * area / Math.PI);
        var checks = new List<MemberCheck>();
        CriteriaIssue? pretension = null;
        void Add(string id, string title, (string C, SectionForces F) at, CalcStep trail) =>
            checks.Add(new MemberCheck(id, title, trail.Norm!, at.C, at.F.X, trail.Verdict?.Utilization ?? 0.0, trail) { Forces = at.F });
        var tension = all.MaxBy(t => t.F.N);
        var slender = Nbr8800.Slenderness(m, false, d / 4, design, length, SlendernessLimit(options, SlendernessKeys.Tension));
        if (slender is { Exempt: true })
            pretension = new(CriteriaIssueKind.Note, "BARRA_PRETENSIONADA", $"Barra marcada como montada com pré-tensão: fora do limite L/r ≤ 300 (L/r = {slender.Ratio:0}). Condição: a barra deve ser efetivamente tracionada na montagem (esticador, porca ou luva), e isso precisa constar no projeto.", Nbr8800.Ref("5.2.8.1"));
        if (slender is { Exempt: false } sl)
            Add("nbr8800.esbeltez", "Esbeltez da barra tracionada", tension, new CalcStep
            {
                Id = "nbr8800.esbeltez",
                Title = "Esbeltez da barra tracionada",
                Formula = "L/r ≤ (L/r)_lim, r = d/4",
                Symbols = [new("L/r", sl.Ratio, "", "índice de esbeltez"), new("(L/r)_lim", sl.Limit, "", sl.Reference.Item is "5.2.8.3" or "5.3.7.2" ? "limite adotado pelo responsável técnico" : "limite recomendado pela norma")],
                Value = sl.Ratio,
                Norm = sl.Reference,
                Verdict = new TrailVerdict(sl.Ratio <= sl.Limit, sl.Ratio / sl.Limit),
            });
        var gross = area * steel.Fy / Nbr8800.GammaA1;
        Add("nbr8800.tracao", "Tração: escoamento da seção bruta", tension, new CalcStep
        {
            Id = "nbr8800.tracao",
            Title = "Tração: escoamento da seção bruta",
            Formula = "N_t,Rd = A_g·f_y/γ_a1",
            Symbols = [new("A_g", area, "m²", "área bruta"), new("f_y", steel.Fy, "kN/m²", "escoamento"), new("γ_a1", Nbr8800.GammaA1, "", "ponderação")],
            Value = gross,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.2.2"),
            Verdict = Nbr8800.Verdict(tension.F.N, gross),
        });
        var rod = Nbr8800Connections.BoltTension(d, BoltMaterial.Rod(steel), force: tension.F.N);
        Add("nbr8800.tracao.rosca", "Tração na parte rosqueada", tension, rod.Trail);
        var notes = new List<CriteriaIssue>
        {
            new(CriteriaIssueKind.Note, "BARRA_REDONDA_ROSCA", "Barra redonda verificada também como barra rosqueada nas pontas (6.3.3.1), com o diâmetro nominal do perfil.", Nbr8800.Ref("6.3.3.1")),
        };
        if (pretension is not null)
            notes.Add(pretension);
        static double Moment(SectionForces f) => Math.Sqrt(f.My * f.My + f.Mz * f.Mz);
        if (pretension is not null && all.Any(t => Moment(t.F) != 0))
        {
            // Pré-tensionada, a barra leva o peso próprio como cabo (flecha ≈ q·L²/(8·N)), não como viga: o momento q·L²/8
            // da análise linear não existe nela. Vale a mesma condição da isenção de 5.2.8.1: a pré-tensão tem de ser aplicada.
            notes.Add(new(CriteriaIssueKind.Note, "BARRA_PRETENSIONADA_PESO_PROPRIO", "Barra pré-tensionada: a flexão do peso próprio no vão não é verificada, porque a barra o leva como cabo, com a pré-tensão aplicada na montagem.", Nbr8800.Ref("5.2.8.1")));
        }
        else if (all.Any(t => Moment(t.F) != 0))
        {
            var bent = all.MaxBy(t => Moment(t.F));
            var flexure = Nbr8800FlexureShapes.SolidCircle(d, steel, Moment(bent.F));
            Add("nbr8800.flexao", "Flexão (peso próprio)", bent, flexure.Trail);
            var worst = all.Where(t => Moment(t.F) != 0)
                .Select(t => (At: t, Step: Nbr8800Combined.Interaction(t.F.N, gross, Moment(t.F), flexure.Resistance)))
                .MaxBy(x => x.Step.Value);
            Add("nbr8800.interacao", "Tração e flexão", worst.At, worst.Step);
            notes.Add(new(CriteriaIssueKind.Note, "BARRA_REDONDA_PESO_PROPRIO", "Barra redonda só de tração com a flexão do peso próprio no vão: interação com a tração na seção bruta (5.5.1.2); o cortante é desprezado.", Nbr8800.Ref("5.5.1.2")));
        }
        return new MemberCheckResult(m.Id, SteelDesignCode.Nbr8800, checks, notes);
    }

    /// <summary>
    /// Cantoneira simples laminada: esbeltez, tração (5.2) e compressão como cantoneira conectada por uma aba (5.3.5.4),
    /// pelo comprimento da barra. Flexão não é verificada: com momento, a barra volta como não verificada.
    /// </summary>
    private static MemberCheckResult SingleAngle(Member m, CatalogProfile profile, AngleSection a, CodeSteel steel, MemberDesign design, IDesignForces forces, IReadOnlyList<string> combinations, bool byName, double length, INetSections? net, IReadOnlyDictionary<string, string> options)
    {
        if (combinations.Count == 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_COMBINACAO_ULTIMA", "Não há combinações últimas nos resultados.");
        var all = StationsOf(forces, m.Id, combinations);
        if (all.All(t => t.F.IsZero))
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas (ausentes ou todos nulos, como no tirante desligado na compressão).");
        var notes = new List<CriteriaIssue>();
        if (byName)
            notes.Add(ByName(profile));
        var p = profile.Properties;
        var bending = all.Any(t => t.F.My != 0 || t.F.Mz != 0);
        if (bending && (p.W1 is null || p.W2 is null))
        {
            notes.Add(new(CriteriaIssueKind.Error, "CANTONEIRA_FLEXAO", "Cantoneira simples com momento fletor e sem o contorno no catálogo para os módulos nos eixos principais."));
            return new MemberCheckResult(m.Id, SteelDesignCode.Nbr8800, Array.Empty<MemberCheck>(), notes);
        }

        var checks = new List<MemberCheck>();
        void Add(string id, string title, (string C, SectionForces F) at, CalcStep trail) =>
            checks.Add(new MemberCheck(id, title, trail.Norm!, at.C, at.F.X, trail.Verdict?.Utilization ?? 0.0, trail) { Forces = at.F });
        var tension = all.MaxBy(t => t.F.N);
        var compression = all.MinBy(t => t.F.N);
        double? nt = null, nc = null;
        bool? compressed = compression.F.N < 0 ? true : tension.F.N > 0 ? false : null;
        if (compressed is not null && Nbr8800.Slenderness(m, compressed, p.Rmin, design, length, SlendernessLimit(options, SlendernessKeys.Tension), SlendernessLimit(options, SlendernessKeys.Compression)) is { Exempt: false } sl)
        {
            var trail = new CalcStep
            {
                Id = "nbr8800.esbeltez",
                Title = sl.Compression ? "Esbeltez da barra comprimida" : "Esbeltez da barra tracionada",
                Formula = "L/r ≤ (L/r)_lim",
                Symbols = [new("L/r", sl.Ratio, "", "maior índice de esbeltez da barra"), new("(L/r)_lim", sl.Limit, "", sl.Reference.Item is "5.2.8.3" or "5.3.7.2" ? "limite adotado pelo responsável técnico" : "limite recomendado pela norma")],
                Value = sl.Ratio,
                Norm = sl.Reference,
                Verdict = new TrailVerdict(sl.Ratio <= sl.Limit, sl.Ratio / sl.Limit),
            };
            Add("nbr8800.esbeltez", trail.Title, sl.Compression ? compression : tension, trail);
        }

        if (tension.F.N > 0)
        {
            var r = Tension(m, p.Area, net, steel, tension.F.N, notes, options);
            nt = r.Resistance;
            Add("nbr8800.tracao", "Tração", tension, r.Trail);
        }

        if (compression.F.N < 0 && !design.SkipBuckling)
        {
            // A aba conectada é a menor (a favor da segurança nas abas desiguais, 5.3.5.4.2): fica como a vertical.
            var shortVertical = a.A <= a.B;
            var angle = shortVertical
                ? new BuiltUpSections.Angle(p.Area, p.Ix, p.Iy, p.CentroidX, p.CentroidY, p.J, a.A, a.B, a.T, p.Rmin)
                : new BuiltUpSections.Angle(p.Area, p.Iy, p.Ix, p.CentroidY, p.CentroidX, p.J, a.B, a.A, a.T, p.Rmin);
            // Nó de torre numa das pontas (ligação lida no modelo): comprimento equivalente da treliça espacial.
            var space = net is not null && new[] { net.At(m.Id, true), net.At(m.Id, false) }.Any(e => e?.SpaceTruss == true);
            // Perna (pilar) de cantoneira: recebe a força pelas duas abas no nó, sem a excentricidade da aba única; flambagem
            // por flexão e flexo-torção nos eixos principais (5.3.2 e 5.3.5.3), com o comprimento entre nós.
            var leg = design.Role == MemberRole.Column;
            var r = leg
                ? Nbr8800Compression.Resistance(Nbr8800Compression.AnglePrincipal(angle).Section with { Elements = new[]
                    {
                        new PlateElement("aba vertical", angle.VerticalLeg, angle.Thickness, PlateGroup.AL3),
                        new PlateElement("aba horizontal", angle.HorizontalLeg, angle.Thickness, PlateGroup.AL3),
                    } }, new UnbracedLengths(length, length, length), steel, axialForce: -compression.F.N)
                : Nbr8800Compression.SingleAngle(angle, length, steel, spaceTruss: space, axialForce: -compression.F.N);
            nc = r.Resistance;
            Add("nbr8800.compressao", "Compressão", compression, r.Trail);
            notes.Add(leg
                ? new(CriteriaIssueKind.Note, "CANTONEIRA_PERNA", "Cantoneira com papel de pilar (perna de torre): carregada pelas duas abas no nó, sem o comprimento equivalente da aba única; flambagem por flexão e flexo-torção nos eixos principais (5.3.2 e 5.3.5.3).")
                : space
                ? new(CriteriaIssueKind.Note, "CANTONEIRA_UMA_ABA", "Cantoneira comprimida de treliça espacial (torre), considerada conectada pela aba menor, com a excentricidade da ligação pelo comprimento equivalente de 5.3.5.4.3.")
                : new(CriteriaIssueKind.Note, "CANTONEIRA_UMA_ABA", "Cantoneira comprimida considerada conectada pela aba menor, com o comprimento da barra entre pontos de trabalho (5.3.5.4.2)."));
        }
        else if (compression.F.N < 0)
        {
            notes.Add(new(CriteriaIssueKind.Note, "FLAMBAGEM_DESLIGADA", "Flambagem por compressão desligada na barra: compressão não verificada."));
        }

        if (bending)
            AngleBending(m, profile, a, steel, design, length, all, nt, nc, Add, notes);

        // Cortante: cada componente na aba paralela a ele (A em pé no z local; deitada, no y), achado do sorteio de 26/12.
        var lyingAngle = m.Section.AxisOnLocalY == SectionAxis.Y;
        foreach (var (id, leg, pick) in new (string, double, Func<SectionForces, double>)[]
            {
                ("nbr8800.cortante.z", lyingAngle ? a.B : a.A, f => f.Vz),
                ("nbr8800.cortante.y", lyingAngle ? a.A : a.B, f => f.Vy),
            })
        {
            var v = all.MaxBy(t => Math.Abs(pick(t.F)));
            if (Math.Abs(pick(v.F)) > 1e-9)
                Add(id, "Força cortante na aba", v, Nbr8800Shear.AngleLeg(leg, a.T, steel, Math.Abs(pick(v.F))).Trail);
        }

        return new MemberCheckResult(m.Id, SteelDesignCode.Nbr8800, checks, notes);
    }

    /// <summary>
    /// Flexão da cantoneira simples nos eixos principais pela AISC 360-22, F10 (a NBR 8800:2024 não a trata), e interação
    /// com a força axial por 5.5.1.2 nos eixos principais. L_b é o maior trecho destravado e C_b = 1.
    /// </summary>
    private static void AngleBending(Member m, CatalogProfile profile, AngleSection a, CodeSteel steel, MemberDesign design, double length,
        List<(string C, SectionForces F)> all, double? nt, double? nc, Action<string, string, (string C, SectionForces F), CalcStep> add, List<CriteriaIssue> notes)
    {
        var p = profile.Properties;
        var props = new SingleAngleProperties(p.Area, p.Rmin, a.T, Math.Max(a.A, a.B), Math.Min(a.A, a.B), p.W1!.Value, p.W2!.Value, p.BetaW ?? 0);
        var lb = new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
            .Select(f => f?.UnbracedLength ?? (f ?? new FlangeBracing()).Segments(length).Max()).Max();
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y;
        var (cos, sin) = (Math.Cos(p.PrincipalAngle), Math.Sin(p.PrincipalAngle));
        // M_y local é o momento em torno do x do perfil em pé (do y deitado); gira para os eixos principais.
        (double M1, double M2) Principal(SectionForces f)
        {
            var (mx, my) = lying ? (f.Mz, f.My) : (f.My, f.Mz);
            return (mx * cos + my * sin, -mx * sin + my * cos);
        }

        var major = Aisc360SingleAngle.Major(props, steel, lb);
        var minor = Aisc360SingleAngle.Minor(props, steel);
        var m1 = all.MaxBy(t => Math.Abs(Principal(t.F).M1));
        var m2 = all.MaxBy(t => Math.Abs(Principal(t.F).M2));
        if (Principal(m1.F).M1 != 0)
            add("aisc360.flexao.maior", "Flexão no eixo principal maior", m1, Aisc360SingleAngle.Major(props, steel, lb, moment: Math.Abs(Principal(m1.F).M1)).Trail);
        if (Principal(m2.F).M2 != 0)
            add("aisc360.flexao.menor", "Flexão no eixo principal menor", m2, Aisc360SingleAngle.Minor(props, steel, Math.Abs(Principal(m2.F).M2)).Trail);

        CalcStep? worst = null;
        (string C, SectionForces F) worstAt = default;
        foreach (var t in all)
        {
            var nRd = t.F.N >= 0 ? nt : nc;
            if (t.F.N != 0 && nRd is null)
                continue;
            var (q1, q2) = Principal(t.F);
            var step = Nbr8800Combined.Interaction(t.F.N, nRd ?? 1.0, q1, major.Resistance, q2, minor.Resistance);
            if (worst is null || step.Value > worst.Value)
                (worst, worstAt) = (step, t);
        }

        if (worst is not null)
            add("nbr8800.interacao", "Força axial e flexão", worstAt, worst);
        notes.Add(new(CriteriaIssueKind.Note, "CANTONEIRA_FLEXAO_AISC", "Flexão da cantoneira simples pela AISC 360-22, F10, nos eixos principais (a NBR 8800:2024 não trata o caso), com γ_a1 da NBR, C_b = 1 e β_w com o sinal desfavorável; interação por 5.5.1.2 nos eixos principais.", Aisc360.Ref("F10")));
    }

    /// <summary>
    /// Vibração do piso pelo caminhar (Anexo I, modo das vigas secundárias) quando o critério traz a massa do piso. A viga
    /// é tomada como mista com o concreto não fissurado e E_c dinâmico (I.1.7), mesmo calculada como aço só; a laje vem
    /// das chaves da viga mista. Devolve o passo ou o motivo de não verificar.
    /// </summary>
    private static (CalcStep? Step, string Why) Vibration(StructuralModel model, Lazy<Reacao.Core.Preprocessing.AnalysisModel?> loaded, Member m, IReadOnlyDictionary<string, string> options, double length)
    {
        double? Get(string key) => options.TryGetValue(key, out var t) && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        if (Get(CompositeBeamKeys.SlabThickness) is not { } tc || Get(CompositeBeamKeys.BeamSpacing) is not { } b || Get(VibrationKeys.FloorWidth) is not { } width)
            return (null, "informe nos critérios a espessura da laje e a distância entre as vigas (viga mista) e a largura do piso.");
        var given = Get(VibrationKeys.FloorMass);
        // Viga sem carga distribuída (a principal que recebe as secundárias nos nós): o modo das vigas secundárias do Anexo I
        // não se aplica a ela. A massa saía só do peso próprio e a vibração reprovava todo W (1443 % no W 610 x 217,0).
        if (given is null && !CarriesFloor(loaded.Value?.Model ?? model, loaded.Value?.MemberPieces, m))
            return (null, string.Empty);
        if ((given ?? FloorMass(loaded.Value?.Model ?? model, loaded.Value?.MemberPieces, m, b)) is not { } mass)
            return (null, "sem carga vertical na viga nos casos permanentes e variáveis (carga em laje de cascas não chega à barra); informe a massa do piso no critério.");
        if (Profile(m.Section) is not var (profile, _) || profile.Shape != ProfileShape.ParallelFlangeI || m.Section.AxisOnLocalY == SectionAxis.Y
            || m.Section.Profile?.Arrangement is not null || SteelGrades.Of(m.Material) is not { } grade)
            return (null, "só em perfil I ou H simples, em pé, com aço conhecido.");
        var p = profile.Properties;
        var d = ((CatalogI)profile.Section).D;
        var alpha = grade.ElasticModulus / Nbr8800Vibration.DynamicConcreteModulus;
        var ib = Nbr8800Vibration.CompositeInertia(p.Area, p.Ix, d, Math.Min(length / 4, b), tc, Get(CompositeBeamKeys.FormHeight) ?? 0, alpha);
        var floor = new WalkingFloor(length, b, ib, tc * tc * tc / 12 / alpha, mass, width, Get(VibrationKeys.Damping) ?? 0.02, Get(VibrationKeys.PeakLimit) ?? 0.05, grade.ElasticModulus);
        var step = Nbr8800Vibration.Walking(floor);
        if (given is null)
            step.Find("nbr8800.vibracao.delta")!.Comment = "m dos casos do modelo: (G + 0,1·Q) vertical sobre a barra, dividido por b e por g (I.1.5, ψ = 0,1).";
        return (step, string.Empty);
    }

    /// <summary>
    /// Massa do piso (kg/m²) pela combinação frequente da vibração (I.1.5: ψ_1 = ψ_2 = 0,1): soma das cargas verticais
    /// distribuídas na barra (e nos trechos dela no modelo de análise) e do peso próprio, com os casos permanentes inteiros
    /// e os variáveis a 0,1, dividida pela distância entre vigas e por g. Nula sem carga.
    /// </summary>
    /// <summary>A barra (ou um trecho dela no modelo de análise) tem carga vertical distribuída em algum caso.</summary>
    private static bool CarriesFloor(StructuralModel model, IReadOnlyDictionary<int, IReadOnlyList<Reacao.Core.Preprocessing.MemberPiece>>? pieces, Member m)
    {
        var ids = pieces is not null && pieces.TryGetValue(m.Id, out var list) ? list.Select(p => p.MemberId).Append(m.Id).ToHashSet() : [m.Id];
        return model.LoadCases.Any(c => c.UniformLoads.Any(l => ids.Contains(l.Member.Id) && l.Direction == LoadDirection.GlobalZ && l.Value != 0)
            || c.DistributedLoads.Any(l => ids.Contains(l.Member.Id) && l.Direction == LoadDirection.GlobalZ && (l.StartValue != 0 || l.EndValue != 0)));
    }

    internal static double? FloorMass(StructuralModel model, IReadOnlyDictionary<int, IReadOnlyList<Reacao.Core.Preprocessing.MemberPiece>>? pieces, Member m, double spacing)
    {
        var ids = pieces is not null && pieces.TryGetValue(m.Id, out var list) ? list.Select(p => p.MemberId).Append(m.Id).ToHashSet() : [m.Id];
        double total = 0;
        foreach (var c in model.LoadCases)
        {
            var psi = model.IsPartialArrangement(c) ? 0 : c.Nature switch { LoadNature.Permanent => 1.0, LoadNature.Variable => 0.1, _ => 0.0 };
            if (psi == 0)
                continue;
            var down = c.UniformLoads.Where(l => ids.Contains(l.Member.Id) && l.Direction == LoadDirection.GlobalZ).Sum(l => -l.Value * l.Member.Length)
                + c.DistributedLoads.Where(l => ids.Contains(l.Member.Id) && l.Direction == LoadDirection.GlobalZ)
                    .Sum(l => -(l.StartValue + l.EndValue) / 2 * ((l.EndPosition ?? l.Member.Length) - l.StartPosition));
            if (c.IncludeSelfWeight)
                down += m.Section.Area * m.Material.UnitWeight * c.SelfWeightFactor * m.Length;
            total += psi * down;
        }

        var mass = total / m.Length / spacing * 1000 / 9.81;
        return mass > 0 ? mass : null;
    }

    /// <summary>
    /// Perfil I do catálogo nas cotas da NBR 8800 (h entre os raios; mesa inclinada com a espessura média, a t_f das tabelas);
    /// nulo nas demais seções.
    /// </summary>
    private static ISection? LocalI(Section section)
    {
        if (section.Profile?.Arrangement is not null || Profile(section) is not var (p, f))
            return null;
        ISection Of(double d, double bf, double tf, double tw, double r) => new(d, bf, tf, tw, d - 2 * tf - 2 * r, p.Properties.Area, p.Properties.Ix, p.Properties.Iy,
            p.Properties.J, p.Properties.Wx, p.Properties.Zx, f.Fabrication == Fabrication.Welded);
        return p.Section switch
        {
            CatalogI i when p.Shape == ProfileShape.ParallelFlangeI => Of(i.D, i.Bf, i.Tf, i.Tw, i.R),
            TaperedISection t => Of(t.D, t.Bf, t.Tf, t.Tw, t.RootRadius),
            _ => null,
        };
    }

    /// <summary>U e I monossimétrico como um I de mesmas cotas, só para achar as forças nas mesas: as resistências de 5.7 não valem para eles.</summary>
    private static ISection? Silhouette(Section section)
    {
        if (section.Profile?.Arrangement is not null || Profile(section) is not var (p, _))
            return null;
        ISection Of(double d, double bf, double tf, double tw) => new(d, bf, tf, tw, d - 2 * tf, p.Properties.Area, p.Properties.Ix, p.Properties.Iy, p.Properties.J, p.Properties.Wx, p.Properties.Zx);
        return p.Section switch
        {
            TaperedChannelSection u => Of(u.D, u.Bf, u.Tf, u.Tw),
            MonosymmetricISection m => Of(m.D, Math.Min(m.Bfs, m.Bfi), Math.Min(m.Tfs, m.Tfi), m.Tw),
            _ => null,
        };
    }

    /// <summary>A norma que verifica a barra de aço desta seção; nula sem perfil de catálogo.</summary>
    public static SteelDesignCode? CodeOf(Section section) =>
        Profile(section) is not var (profile, family) ? null
        : family.Fabrication == Fabrication.ColdFormed && !(profile.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube && section.Profile?.Arrangement is null)
            ? SteelDesignCode.Nbr14762 : SteelDesignCode.Nbr8800;

    private static (CatalogProfile Profile, ProfileFamily Family)? Profile(Section section)
    {
        if (section.Profile is not { } reference)
        {
            // Seção sem a referência do catálogo (arquivo antigo ou exemplo): o perfil de mesmo nome e mesma área.
            var match = ProfileCatalogs.WithUser
                .SelectMany(c => c.Profiles.Where(p => p.Designation == section.Name).Select(p => (Profile: p, Family: c.Family(p.Family))))
                .Where(t => section.Area > 0 && Math.Abs(t.Profile.Properties.Area - section.Area) <= 0.01 * section.Area)
                .ToList();
            return match.Count > 0 ? match[0] : null;
        }

        var catalog = ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog);
        if (catalog is null || !catalog.TryFind(reference.Designation, out var profile))
            return null;
        return (profile, catalog.Family(profile.Family));
    }
}
