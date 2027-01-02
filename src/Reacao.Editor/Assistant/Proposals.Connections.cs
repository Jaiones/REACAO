using Reacao.Core.Model;
using Reacao.Connections.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Chapa da ligação (m) e o aço pelo nome do catálogo.</summary>
public sealed record ChapaLigacao(double Espessura, double Largura, double Altura, string Aco);

/// <summary>Cantoneira de alma (m) e o aço pelo nome do catálogo.</summary>
public sealed record CantoneiraLigacao(double AbaViga, double AbaApoio, double Espessura, double Comprimento, string Aco);

/// <summary>Grupo de parafusos (m): linhas ao longo da altura, colunas na direção da viga.</summary>
public sealed record ParafusosLigacao(double Diametro, string Material, int Linhas, int Colunas, double Espacamento, double Gabarito,
    double Borda, double Extremidade, bool RoscaNoPlano = true);

/// <summary>Solda de filete: perna e comprimento em m, f_w do eletrodo em MPa (485 no E70XX).</summary>
public sealed record SoldaLigacao(double Perna, double Comprimento, double Fw = 485);

/// <summary>
/// Acrescenta uma ligação de aço (formato 18, ADR 0242 e 0160) no nó <c>No</c>, entre a barra que apoia (<c>Apoio</c>) e
/// a apoiada (<c>Apoiada</c>). <c>Ligacao</c>: chapa_cisalhamento (chapa, parafusos, solda), cantoneiras (cantoneiras,
/// parafusos na viga e parafusosApoio) ou chapa_extremidade (chapa, parafusos, soldaMesas, soldaAlma). <c>Face</c>: mesa ou
/// alma do pilar, ou viga (alma de outra viga). As medidas são as que o usuário deu; a verificação é do Reacao.Connections.
/// </summary>
public sealed record ConnectionOp(string Ligacao, int No, int Apoio, int Apoiada, string Face = "mesa", ChapaLigacao? Chapa = null,
    CantoneiraLigacao? Cantoneiras = null, ParafusosLigacao? Parafusos = null, ParafusosLigacao? ParafusosApoio = null,
    SoldaLigacao? Solda = null, SoldaLigacao? SoldaMesas = null, SoldaLigacao? SoldaAlma = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Build(d);
        var parts = c switch
        {
            ShearPlateConnection s => $"chapa de cisalhamento {Plate(s.Plate)}; {Bolts(s.Bolts)}; solda {Weld(s.Weld)}",
            DoubleAngleConnection a => $"duas cantoneiras {F(a.Angles.LegOnBeam * 1000)} × {F(a.Angles.LegOnSupport * 1000)} × {F(a.Angles.Thickness * 1000)} mm, " +
                $"{F(a.Angles.Length * 1000)} mm, {a.Angles.Steel}; na viga {Bolts(a.BeamBolts)}; no apoio {Bolts(a.SupportBolts)}",
            EndPlateConnection e => $"chapa de extremidade {Plate(e.Plate)}; {Bolts(e.Bolts)}; solda das mesas {Weld(e.FlangeWeld)}; solda da alma {Weld(e.WebWeld)}",
            _ => "",
        };
        var face = c.Face switch { SupportFace.ColumnFlange => "mesa do pilar", SupportFace.ColumnWeb => "alma do pilar", _ => "alma da viga" };
        return [new ProposalChange($"ligação {c.Id} no nó {c.Node}", "—", $"barra {c.SupportedMember} na barra {c.SupportingMember} ({face}): {parts}")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var c = Build(d);
        return new EditCommand("edit.addConnection", doc => doc with { Connections = doc.Connections.Add(ConnectionStamp.Stamp(ModelBridge.ToModel(doc), c)) }, c.Id, c.Node);
    }

    private SteelConnection Build(ModelDocument d)
    {
        if (!d.Nodes.ContainsKey(No))
            throw new ProposalException($"O nó {No} não existe.");
        if (Apoio == Apoiada)
            throw new ProposalException($"A barra que apoia e a apoiada são a mesma barra ({Apoio}): a ligação é entre duas barras diferentes.");
        foreach (var (member, role) in new[] { (Apoio, "que apoia"), (Apoiada, "apoiada") })
        {
            if (!d.Members.TryGetValue(member, out var m))
                throw new ProposalException($"A barra {role} {member} não existe.");
            if (m.Start.Id != No && m.End.Id != No)
                throw new ProposalException($"A barra {role} {member} não termina no nó {No}: divida a barra no nó antes de ligar.");
        }

        if (d.Connections.Any(x => x.Node == No && x.SupportedMember == Apoiada))
            throw new ProposalException($"A barra {Apoiada} já tem ligação no nó {No}.");
        var face = Plain(Face) switch
        {
            "mesa" or "mesa do pilar" => SupportFace.ColumnFlange,
            "alma" or "alma do pilar" => SupportFace.ColumnWeb,
            "viga" or "alma da viga" => SupportFace.GirderWeb,
            _ => throw new ProposalException($"Face \"{Face}\" desconhecida: use mesa, alma ou viga."),
        };
        var id = d.Connections.IsEmpty ? 1 : d.Connections.Max(x => x.Id) + 1;
        try
        {
            return Plain(Ligacao) switch
            {
                "chapa_cisalhamento" or "chapa de cisalhamento" => new ShearPlateConnection(id, No, Apoio, Apoiada, face,
                    Plate(Need(Chapa, "chapa")), Bolts(Need(Parafusos, "parafusos")), Weld(Need(Solda, "solda"))),
                "cantoneiras" or "cantoneiras duplas" => new DoubleAngleConnection(id, No, Apoio, Apoiada, face,
                    Angles(Need(Cantoneiras, "cantoneiras")), Bolts(Need(Parafusos, "parafusos")), Bolts(Need(ParafusosApoio, "parafusosApoio"))),
                "chapa_extremidade" or "chapa de extremidade" => new EndPlateConnection(id, No, Apoio, Apoiada, face,
                    Plate(Need(Chapa, "chapa")), Bolts(Need(Parafusos, "parafusos")), Weld(Need(SoldaMesas, "soldaMesas")), Weld(Need(SoldaAlma, "soldaAlma"))),
                _ => throw new ProposalException($"Ligação \"{Ligacao}\" desconhecida: use chapa_cisalhamento, cantoneiras ou chapa_extremidade."),
            };
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }

    private static T Need<T>(T? value, string field) where T : class =>
        value ?? throw new ProposalException($"Falta o campo {field} desta ligação.");

    private static string Steel(string name) =>
        Reacao.Catalogs.Materials.SteelGrades.Find(name ?? "")?.Name ?? throw new ProposalException($"Aço \"{name}\" fora do catálogo (por exemplo A36 ou A572-50).");

    // Chapa, cantoneira e solda de ligação ficam em milímetros; acima de 10 cm de espessura ou 3 m de lado é unidade trocada.
    private static ConnectionPlate Plate(ChapaLigacao c)
    {
        Small("Espessura da chapa", c.Espessura, 0.1, "mm");
        Small("Lado da chapa", Math.Max(c.Largura, c.Altura), 3, "mm");
        return new(c.Espessura, c.Largura, c.Altura, Steel(c.Aco));
    }

    private static AngleCleat Angles(CantoneiraLigacao c)
    {
        Small("Espessura da cantoneira", c.Espessura, 0.1, "mm");
        Small("Aba da cantoneira", Math.Max(Math.Max(c.AbaViga, c.AbaApoio), c.Comprimento), 3, "mm");
        return new(c.AbaViga, c.AbaApoio, c.Espessura, c.Comprimento, Steel(c.Aco));
    }

    private static BoltGroup Bolts(ParafusosLigacao p)
    {
        Small("Diâmetro do parafuso", p.Diametro, 0.1, "mm");
        Small("Espaçamento dos parafusos", Math.Max(p.Espacamento, p.Gabarito), 3, "mm");
        return BoltsOf(p);
    }

    private static BoltGroup BoltsOf(ParafusosLigacao p) => new(p.Diametro, ConnectionMaterials.Bolt(p.Material ?? "").Name, p.Linhas, p.Colunas,
        p.Espacamento, p.Gabarito, p.Borda, p.Extremidade, p.RoscaNoPlano);

    private static FilletWeld Weld(SoldaLigacao s)
    {
        Small("Perna da solda", s.Perna, 0.1, "mm");
        Small("Comprimento da solda", s.Comprimento, 3, "mm");
        return new(s.Perna, s.Comprimento, s.Fw * 1000);
    }

    private static string Plate(ConnectionPlate p) => $"{F(p.Thickness * 1000)} × {F(p.Width * 1000)} × {F(p.Height * 1000)} mm, {p.Steel}";

    private static string Bolts(BoltGroup b) => $"{b.Count} parafusos {b.Grade} Ø{F(b.Diameter * 1000)} mm ({b.Rows} × {b.Columns})";

    private static string Weld(FilletWeld w) => $"filete {F(w.Leg * 1000)} mm × {F(w.Length * 1000)} mm, f_w {F(w.ElectrodeStrength / 1000)} MPa";
}

/// <summary>
/// Põe um modelo pronto da biblioteca de Ligações (ADR 0161 e 0164), com os valores iniciais dele pelos perfis, como o
/// botão da lista na janela: com <c>Ligacao</c>, troca essa ligação (mesmo nó, barras e face); sem ela, acrescenta uma
/// no nó <c>No</c> entre <c>Apoio</c> e <c>Apoiada</c> na <c>Face</c>. <c>Modelo</c> pelo nome de <see cref="Names"/>;
/// o que não serve no nó é recusado com a lista dos que servem.
/// </summary>
public sealed record ConnectionTemplateOp(string Modelo, int? Ligacao = null, int No = 0, int Apoio = 0, int Apoiada = 0, string Face = "mesa")
    : ProposalOperation
{
    /// <summary>Nomes da proposta para os modelos prontos.</summary>
    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        ["chapa_cisalhamento"] = nameof(Reacao.Connections.Design.ConnectionKind.ShearPlate),
        ["cantoneiras"] = nameof(Reacao.Connections.Design.ConnectionKind.DoubleAngle),
        ["chapa_extremidade"] = nameof(Reacao.Connections.Design.ConnectionKind.EndPlate),
        ["chapa_extremidade_estendida"] = nameof(ClassicKind.ExtendedEndPlate),
        ["viga_soldada"] = nameof(ClassicKind.WeldedBeam),
        ["chapas_mesas"] = nameof(ClassicKind.MomentFlangePlates),
        ["tes_mesas"] = nameof(ClassicKind.MomentFlangeTees),
        ["cantoneira_assento"] = nameof(ClassicKind.SeatedAngle),
        ["assento_enrijecido"] = nameof(ClassicKind.StiffenedSeat),
        ["te_assento"] = nameof(ClassicKind.SeatTee),
        ["te"] = nameof(ClassicKind.Tee),
        ["rigida_alma"] = nameof(ClassicKind.WebContinuity),
        ["joelho"] = nameof(ClassicKind.HaunchedKnee),
    };

    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var (old, c) = Build(d);
        return [new ProposalChange($"ligação {c.Id} no nó {c.Node}", old is null ? "—" : GenerateConnectionsOp.Kind(old),
            $"modelo pronto {Plain(Modelo)}: barra {c.SupportedMember} na barra {c.SupportingMember}")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var (old, c) = Build(d);
        return old is null ? ConnectionEdits.Add(c) : ConnectionEdits.Replace(c);
    }

    private (SteelConnection? Old, SteelConnection New) Build(ModelDocument d)
    {
        var old = Ligacao is { } wanted
            ? d.Connections.FirstOrDefault(x => x.Id == wanted) ?? throw new ProposalException($"A ligação {wanted} não existe.")
            : null;
        var (id, node, support, beam) = old is null ? (ConnectionEdits.NextId(d), No, Apoio, Apoiada) : (old.Id, old.Node, old.SupportingMember, old.SupportedMember);
        if (old is null && ConnectionEdits.Problem(d, node, support, beam) is { } problem)
            throw new ProposalException(problem);
        var face = old?.Face ?? Plain(Face) switch
        {
            "mesa" or "mesa do pilar" => SupportFace.ColumnFlange,
            "alma" or "alma do pilar" => SupportFace.ColumnWeb,
            "viga" or "alma da viga" => SupportFace.GirderWeb,
            _ => throw new ProposalException($"Face \"{Face}\" desconhecida: use mesa, alma ou viga."),
        };
        if (!Names.TryGetValue(Plain(Modelo).Replace(' ', '_'), out var kind))
            throw new ProposalException($"Modelo \"{Modelo}\" desconhecido: use {string.Join(", ", Names.Keys)}.");

        var model = ModelBridge.ToModel(d);
        var options = Reacao.Connections.Design.ConnectionLibrary.Options(model, id, node, support, beam, face)
            .Where(o => o.Fits && o.Connection is not null).Select(o => (Kind: o.Kind.ToString(), o.Connection!))
            .Concat(ClassicTemplates.Options(model, id, node, support, beam, face).Select(o => (Kind: o.Kind.ToString(), (SteelConnection)o.Connection)))
            .ToList();
        var chosen = options.FirstOrDefault(o => o.Kind == kind).Item2;
        if (chosen is null)
        {
            var fits = Names.Where(n => options.Any(o => o.Kind == n.Value)).Select(n => n.Key).ToList();
            throw new ProposalException($"O modelo {Plain(Modelo)} não serve nessa ligação" +
                (fits.Count == 0 ? " e nenhum modelo pronto serve (as barras precisam de perfil I de catálogo)." : $"; servem: {string.Join(", ", fits)}."));
        }

        return (old, chosen);
    }
}
