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
        return new EditCommand("edit.addConnection", doc => doc with { Connections = doc.Connections.Add(c) }, c.Id, c.Node);
    }

    private SteelConnection Build(ModelDocument d)
    {
        if (!d.Nodes.ContainsKey(No))
            throw new ProposalException($"O nó {No} não existe.");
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

    private static ConnectionPlate Plate(ChapaLigacao c) => new(c.Espessura, c.Largura, c.Altura, Steel(c.Aco));

    private static AngleCleat Angles(CantoneiraLigacao c) => new(c.AbaViga, c.AbaApoio, c.Espessura, c.Comprimento, Steel(c.Aco));

    private static BoltGroup Bolts(ParafusosLigacao p) => new(p.Diametro, ConnectionMaterials.Bolt(p.Material ?? "").Name, p.Linhas, p.Colunas,
        p.Espacamento, p.Gabarito, p.Borda, p.Extremidade, p.RoscaNoPlano);

    private static FilletWeld Weld(SoldaLigacao s) => new(s.Perna, s.Comprimento, s.Fw * 1000);

    private static string Plate(ConnectionPlate p) => $"{F(p.Thickness * 1000)} × {F(p.Width * 1000)} × {F(p.Height * 1000)} mm, {p.Steel}";

    private static string Bolts(BoltGroup b) => $"{b.Count} parafusos {b.Grade} Ø{F(b.Diameter * 1000)} mm ({b.Rows} × {b.Columns})";

    private static string Weld(FilletWeld w) => $"filete {F(w.Leg * 1000)} mm × {F(w.Length * 1000)} mm, f_w {F(w.ElectrodeStrength / 1000)} MPa";
}
