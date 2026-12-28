using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Lance de escada no modelo (formato 61, ADR 0283), com as reações dele nas vigas e lajes embaixo de cada ponta. Início é o apoio
/// de baixo e fim, o de cima: o meio da largura, em m. Escada em L ou U é um lance por trecho.
/// </summary>
/// <param name="Escada">Número da escada a trocar; nulo = nova.</param>
/// <param name="CasoUso">Caso variável do pavimento; nulo = o único do modelo ou, sem nenhum, "Uso", criado aqui.</param>
/// <param name="NoTerreno">O apoio de baixo é no terreno: a reação dele não entra na estrutura.</param>
public sealed record StairOp(double[] Inicio, double[] Fim, double Largura, int Espelhos, double Espessura, double PatamarInicio = 0, double PatamarFim = 0,
    double Revestimento = 1, double Uso = 3, double Fck = 25, double Bitola = 0.010, bool NoTerreno = false, int? Escada = null, string? Nome = null,
    string CasoPermanente = StairEdits.DeadCase, string? CasoUso = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var s = Checked(d);
        var who = $"escada {s.Id}{(s.Name.Length > 0 ? $" ({s.Name})" : "")}";
        var old = d.Stairs.FirstOrDefault(x => x.Id == s.Id);
        var changes = new List<ProposalChange>
        {
            new(who, old is null ? "—" : Text(old), Text(s)),
            new($"{who}, casos", "—", $"{CasoPermanente} (permanente) e {Live(d)} (uso, {F(s.Live)} kN/m²)"),
        };
        foreach (var (end, name) in StairEdits.Ends(d, s).Zip(["apoio de baixo", "apoio de cima"]))
        {
            var on = string.Join(", ", end.Beams.Select(b => $"viga {b}").Concat(end.Slabs.Select(p => $"laje {p}")));
            changes.Add(new($"{who}, {name}", "—", s.OnGround && name == "apoio de baixo" ? "no terreno, fora da estrutura"
                : (on.Length > 0 ? $"{on}: permanente {F(Math.Round(end.Dead, 2))} e uso {F(Math.Round(end.Live, 2))} kN/m na largura" : "")
                    + (end.Missing > 0 ? $"{(on.Length > 0 ? "; " : "")}ATENÇÃO: {F(Math.Round(end.Missing, 2))} m sem viga nem laje embaixo, carga fora do cálculo" : "")));
        }

        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => StairEdits.Set(Checked(d), CasoPermanente, Live(d));

    private static string Text(StairRun s) => $"{s.Risers} espelhos de {F(Math.Round(s.Riser * 100, 1))} cm e piso de {F(Math.Round(s.Tread * 100, 1))} cm, vão {F(Math.Round(s.Span, 2))} m, largura {F(s.Width)} m, h {F(s.Thickness * 100)} cm";

    private string Live(ModelDocument d)
    {
        if (!string.IsNullOrWhiteSpace(CasoUso))
            return CasoUso;
        var cases = StairEdits.LiveCases(d);
        return cases.Count switch
        {
            0 => StairEdits.LiveCase,
            1 => cases[0].Name,
            _ => throw new ProposalException($"Diga em casoUso qual caso recebe a carga de uso da escada: {string.Join(", ", cases.Select(c => c.Name))}."),
        };
    }

    private StairRun Checked(ModelDocument d)
    {
        if (Inicio is not { Length: 3 } a || Fim is not { Length: 3 } b)
            throw new ProposalException("inicio e fim precisam das três coordenadas [x, y, z] em m.");
        if (Escada is { } id && d.Stairs.All(s => s.Id != id))
            throw new ProposalException($"A escada {id} não existe.");
        if (string.IsNullOrWhiteSpace(CasoPermanente))
            throw new ProposalException("Dê um nome ao caso permanente da escada.");
        var stair = new StairRun(Escada ?? StairEdits.NextId(d), new(a[0], a[1], a[2]), new(b[0], b[1], b[2]), Largura, Espelhos, Espessura)
        {
            Name = Nome?.Trim() ?? "", StartLanding = PatamarInicio, EndLanding = PatamarFim, Finish = Revestimento, Live = Uso, Fck = Fck,
            BarDiameter = Bitola, OnGround = NoTerreno,
        };
        return stair.Validate() is [var error, ..] ? throw new ProposalException(error) : stair;
    }
}

/// <summary>Apaga a escada e a carga dela nos casos.</summary>
public sealed record RemoveStairOp(int Escada) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d) => d.Stairs.Any(s => s.Id == Escada)
        ? [new($"escada {Escada}", "no modelo", "apagada, com a carga dela nos casos")]
        : throw new ProposalException($"A escada {Escada} não existe.");

    internal override EditCommand ToEdit(ModelDocument d)
    {
        Describe(d);
        return StairEdits.Remove(Escada);
    }
}
