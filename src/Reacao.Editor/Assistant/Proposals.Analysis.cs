using Reacao.Codes.Seismic;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Define a imperfeição geométrica inicial por desaprumo do cálculo (formato 16, ADR 0240): <c>Direcao</c> +X, −X, +Y,
/// −Y, "todas" (as quatro, pelas combinações) ou "nenhuma", e a razão h/n (padrão 333).
/// </summary>
public sealed record ImperfectionOp(string Direcao, double Razao = 333) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var imperfection = Value();
        try
        {
            Edit(imperfection).Apply(d);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }

        List<ProposalChange> changes = [new ProposalChange("imperfeição geométrica do cálculo", CriteriaEdits.HasSwayEnvelope(d) ? AllText : Text(d.Analysis.Imperfection), All ? $"{AllText}, h/{F(Razao)}, com as combinações geradas de novo" : Text(imperfection))];
        // O desaprumo da NBR 8800 é h/333; muito acima disso costuma ser número trocado (h/10 em vez de h/1000).
        if ((All || imperfection is not null) && Razao < 200)
            changes.Add(new ProposalChange("observação", "—", $"desaprumo h/{F(Razao)} é bem maior que o h/333 da NBR 8800: confirme com o usuário"));
        return changes;
    }

    internal override EditCommand ToEdit(ModelDocument d) => Edit(Value());

    private const string AllText = "desaprumo em +X, −X, +Y e −Y no mesmo cálculo";

    private bool All => Direcao?.Trim().ToUpperInvariant() is "TODAS" or "QUATRO";

    private EditCommand Edit(SwayImperfection? value) => CriteriaEdits.SetSway(value, All ? Razao : null);

    private SwayImperfection? Value()
    {
        Finite("Imperfeição", Razao);
        return Direcao?.Trim().ToUpperInvariant().Replace('−', '-') switch
        {
            "NENHUMA" or "TODAS" or "QUATRO" or "" or null => null,
            "+X" or "X" => new SwayImperfection(1, 0, Razao),
            "-X" => new SwayImperfection(-1, 0, Razao),
            "+Y" or "Y" => new SwayImperfection(0, 1, Razao),
            "-Y" => new SwayImperfection(0, -1, Razao),
            _ => throw new ProposalException($"Direção \"{Direcao}\" desconhecida: use +X, -X, +Y, -Y, todas ou nenhuma."),
        };
    }

    private static string Text(SwayImperfection? i) => i is null ? "nenhuma"
        : $"desaprumo h/{F(i.Ratio)} em {(i.X != 0 ? (i.X > 0 ? "+X" : "-X") : (i.Y > 0 ? "+Y" : "-Y"))}";
}

/// <summary>
/// Acrescenta um caso sísmico por espectro de resposta (formato 16, ADR 0240). A proposta só descreve o caso; o espectro
/// vem de uma de três fontes: a NBR 15421 pelos dados do usuário (<c>AgG</c>, <c>ClasseTerreno</c>, <c>Categoria</c> de
/// utilização e <c>Sistema</c> da Tabela 6), montada pelo <see cref="Nbr15421Spectrum"/> e gravada por pontos com escala
/// I/R e os parâmetros da norma; o espectro de outro caso sísmico do modelo (<c>EspectroDe</c>); ou os pontos que o usuário
/// informou (<c>Periodos</c> em s e <c>Aceleracoes</c> em m/s²). Quem calcula a aceleração é a norma e o motor.
/// </summary>
public sealed record SeismicCaseOp(string Nome, string? EspectroDe = null, IReadOnlyList<double>? Periodos = null,
    IReadOnlyList<double>? Aceleracoes = null, double FatorX = 1, double FatorY = 1, double FatorZ = 0, string Direcoes = "srss",
    double Amortecimento = 0.05, double? AgG = null, string? ClasseTerreno = null, int Categoria = 1, string? Sistema = null)
    : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var c = Case(d);
        var spectrum = AgG is not null && c.Spectrum is TabulatedSpectrum { Source: { } p }
            ? $"NBR 15421: zona {p[Nbr15421Spectrum.Keys.Zone]}, ag/g {p[Nbr15421Spectrum.Keys.GroundAcceleration]}, classe {p[Nbr15421Spectrum.Keys.SiteClass]}, " +
              $"I {p[Nbr15421Spectrum.Keys.Importance]}, R {p[Nbr15421Spectrum.Keys.ResponseModification]}, Cd {p[Nbr15421Spectrum.Keys.DisplacementAmplification]} (escala I/R)"
            : EspectroDe is null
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
        if (new object?[] { AgG, EspectroDe, Periodos ?? Aceleracoes }.Count(x => x is not null) > 1)
            throw new ProposalException("Caso sísmico: informe o espectro de um jeito só: pela NBR 15421, por outro caso ou por pontos.");
        if (AgG is { } ag)
            return Nbr15421(ag);
        if (EspectroDe is not null)
        {
            return d.SeismicCases.FirstOrDefault(s => s.Name == EspectroDe.Trim())?.Spectrum
                ?? throw new ProposalException($"Não há caso sísmico \"{EspectroDe}\" de onde tirar o espectro.");
        }

        if (Periodos is null || Aceleracoes is null)
            throw new ProposalException(
                "Caso sísmico: informe o espectro, pela NBR 15421 (ag/g, classe do terreno, categoria e sistema), por outro caso sísmico do modelo ou pelos pontos (períodos em s e acelerações em m/s²) que o usuário der.");
        try
        {
            return new TabulatedSpectrum(Periodos, Aceleracoes);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException(e.Message);
        }
    }

    /// <summary>Espectro da NBR 15421 por pontos, com escala I/R e os parâmetros da norma (o mesmo caminho da tela).</summary>
    private TabulatedSpectrum Nbr15421(double ag)
    {
        if (!Enum.TryParse<SiteClass>(ClasseTerreno?.Trim(), ignoreCase: true, out var site) || !Enum.IsDefined(site))
            throw new ProposalException($"Classe do terreno \"{ClasseTerreno}\" desconhecida: use A, B, C, D ou E (NBR 15421, 6.2).");
        if (string.IsNullOrWhiteSpace(Sistema))
            throw new ProposalException("Caso sísmico pela NBR 15421: informe o sistema sismo-resistente da Tabela 6 (dele saem R e Cd). Sistemas: " +
                string.Join(", ", SeismicSystem.All.Select(x => x.Id)) + ".");
        try
        {
            var system = SeismicSystem.Find(Sistema.Trim());
            var spectrum = new Nbr15421Spectrum(ag, site) { Importance = Nbr15421Spectrum.ImportanceFactor(Categoria), System = system };
            var points = TabulatedSpectrum.From(spectrum);
            return new TabulatedSpectrum(points.Periods, points.Accelerations, spectrum.Importance / system.R) { Source = points.Source };
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            throw new ProposalException(e.Message + (SeismicSystem.All.All(x => x.Id != Sistema) && ProposalNames.Nearest(Sistema, SeismicSystem.All.Select(x => x.Id)) is { } g ? $" Você quis dizer \"{g}\"?" : ""));
        }
    }
}
