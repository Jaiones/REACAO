using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Define a imperfeição geométrica inicial por desaprumo do cálculo (formato 16, ADR 0240): <c>Direcao</c> +X, −X, +Y,
/// −Y ou "nenhuma", e a razão h/n (padrão 333).
/// </summary>
public sealed record ImperfectionOp(string Direcao, double Razao = 333) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var imperfection = Value();
        try
        {
            CriteriaEdits.SetImperfection(imperfection).Apply(d);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }

        return [new ProposalChange("imperfeição geométrica do cálculo", Text(d.Analysis.Imperfection), Text(imperfection))];
    }

    internal override EditCommand ToEdit(ModelDocument d) => CriteriaEdits.SetImperfection(Value());

    private SwayImperfection? Value()
    {
        Finite("Imperfeição", Razao);
        return Direcao?.Trim().ToUpperInvariant().Replace('−', '-') switch
        {
            "NENHUMA" or "" or null => null,
            "+X" or "X" => new SwayImperfection(1, 0, Razao),
            "-X" => new SwayImperfection(-1, 0, Razao),
            "+Y" or "Y" => new SwayImperfection(0, 1, Razao),
            "-Y" => new SwayImperfection(0, -1, Razao),
            _ => throw new ProposalException($"Direção \"{Direcao}\" desconhecida: use +X, -X, +Y, -Y ou nenhuma."),
        };
    }

    private static string Text(SwayImperfection? i) => i is null ? "nenhuma"
        : $"desaprumo h/{F(i.Ratio)} em {(i.X != 0 ? (i.X > 0 ? "+X" : "-X") : (i.Y > 0 ? "+Y" : "-Y"))}";
}

/// <summary>
/// Acrescenta um caso sísmico por espectro de resposta (formato 16, ADR 0240). A proposta só descreve o caso: o espectro
/// é o de outro caso sísmico do modelo (<c>EspectroDe</c>) ou os pontos que o usuário informou (<c>Periodos</c> em s e
/// <c>Aceleracoes</c> em m/s²); quem calcula é o motor.
/// </summary>
public sealed record SeismicCaseOp(string Nome, string? EspectroDe = null, IReadOnlyList<double>? Periodos = null,
    IReadOnlyList<double>? Aceleracoes = null, double FatorX = 1, double FatorY = 1, double FatorZ = 0, string Direcoes = "srss",
    double Amortecimento = 0.05) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Case(d);
        var spectrum = EspectroDe is null
            ? $"{(c.Spectrum is TabulatedSpectrum t ? t.Periods.Count : 0)} pontos informados"
            : $"o mesmo do caso {EspectroDe}";
        return [new ProposalChange($"caso sísmico {c.Name}", "—",
            $"espectro {spectrum}; fatores X {F(c.FactorX)}, Y {F(c.FactorY)}, Z {F(c.FactorZ)}; " +
            $"direções {(c.Directions == DirectionCombination.Srss ? "SRSS" : "30%")}; amortecimento {F(c.Damping)}")];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var c = Case(d);
        return new EditCommand("edit.addSeismicCase", doc => doc with { SeismicCases = doc.SeismicCases.Add(c) }, c.Name);
    }

    private SeismicCase Case(ModelDocument d)
    {
        var name = Nome?.Trim();
        if (string.IsNullOrEmpty(name))
            throw new ProposalException("Caso sísmico: informe o nome.");
        if (d.SeismicCases.Any(s => s.Name == name))
            throw new ProposalException($"Já existe o caso sísmico \"{name}\".");
        Finite("Caso sísmico", FatorX, FatorY, FatorZ, Amortecimento);
        if (FatorX < 0 || FatorY < 0 || FatorZ < 0 || FatorX + FatorY + FatorZ == 0)
            throw new ProposalException("Caso sísmico: os fatores das direções não podem ser negativos nem todos nulos.");
        if (Amortecimento is <= 0 or >= 1)
            throw new ProposalException("Caso sísmico: o amortecimento fica entre 0 e 1 (0,05 = 5 %).");
        var directions = Direcoes?.Trim().ToLowerInvariant() switch
        {
            "srss" => DirectionCombination.Srss,
            "percent30" or "30%" => DirectionCombination.Percent30,
            _ => throw new ProposalException($"Combinação das direções \"{Direcoes}\" desconhecida: use srss ou percent30."),
        };
        return new SeismicCase(name, Spectrum(d))
        {
            FactorX = FatorX,
            FactorY = FatorY,
            FactorZ = FatorZ,
            Directions = directions,
            Damping = Amortecimento,
        };
    }

    private IDesignSpectrum Spectrum(ModelDocument d)
    {
        if (EspectroDe is not null)
        {
            if (Periodos is not null || Aceleracoes is not null)
                throw new ProposalException("Caso sísmico: informe o espectro por outro caso ou por pontos, não os dois.");
            return d.SeismicCases.FirstOrDefault(s => s.Name == EspectroDe.Trim())?.Spectrum
                ?? throw new ProposalException($"Não há caso sísmico \"{EspectroDe}\" de onde tirar o espectro.");
        }

        // shortcut: sem o espectro da NBR 15421 no Reação (a norma não está na pasta), o espectro vem por pontos do usuário.
        if (Periodos is null || Aceleracoes is null)
            throw new ProposalException(
                "Caso sísmico: informe o espectro, por outro caso sísmico do modelo ou pelos pontos (períodos em s e acelerações em m/s²) que o usuário der. O espectro da NBR 15421 ainda não está no Reação.");
        try
        {
            return new TabulatedSpectrum(Periodos, Aceleracoes);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }
}
