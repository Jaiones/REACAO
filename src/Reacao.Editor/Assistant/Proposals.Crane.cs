using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Ponte rolante do <c>gerar_galpao</c>, com os mesmos dados da tela do gerador: altura do eixo da viga de rolamento (m),
/// seção, distância entre as rodas de um lado (m, 0 = uma roda), cargas máxima e mínima por roda sem impacto, carga içada,
/// peso do trole e, nas pontes de cabine, peso total (kN). Impacto (C.1), força transversal (C.2, Tabela C.1) e
/// longitudinal (C.2) saem da ABNT NBR 6120:2019; a flecha limite é L/600 abaixo de 200 kN içados e L/800 a partir deles
/// (ABNT NBR 8800:2024, Tabela B.1). <c>Operacao</c>: pendente (controle pendente ou remoto) ou cabine.
/// </summary>
public sealed record PonteRolante(double Altura, string SecaoViga, double DistanciaRodas, double CargaMaxRoda, double CargaMinRoda,
    double CargaIcada, double PesoTrole, double? PesoTotal = null, string Operacao = "pendente", double Afastamento = 0.5, double? Passo = null)
{
    private CraneOperation Mode => Operacao?.Trim().ToLowerInvariant() switch
    {
        "pendente" or "remoto" => CraneOperation.PendantOrRemote,
        "cabine" => CraneOperation.Cab,
        _ => throw new ProposalException($"Operação da ponte \"{Operacao}\" desconhecida: use pendente ou cabine."),
    };

    internal string Describe()
    {
        Check();
        return $"eixo da viga a {Altura:0.###} m, {SecaoViga}, rodas a {DistanciaRodas:0.###} m, {CargaMaxRoda:0.##}/{CargaMinRoda:0.##} kN por roda, " +
            $"{CargaIcada:0.##} kN içados, {(Passo is { } p ? $"casos a cada {p:0.###} m" : "casos nas posições críticas de cada vão")} no grupo da ponte (NBR 6120:2019, Anexo C)";
    }

    internal GeneratorEdits.ShedCrane ToCrane(Section beam)
    {
        Check();
        var annexes = Nbr6120.Edition2019.Rules.Annexes;
        double[] offsets = DistanciaRodas > 0 ? [0.0, DistanciaRodas] : [0.0];
        var wheels = new CraneWheels(offsets, CargaMaxRoda, CargaMinRoda, annexes.CraneVerticalImpact(Mode),
            annexes.CraneTransverseForce(Mode, CargaIcada, PesoTrole, PesoTotal ?? 0).Force, annexes.CraneLongitudinalForce(offsets.Length * CargaMaxRoda));
        return new GeneratorEdits.ShedCrane(Altura, beam, wheels, Afastamento, Passo, DeflectionRatio: CargaIcada < 200 ? 600 : 800);
    }

    private void Check()
    {
        double[] v = [Altura, DistanciaRodas, CargaMaxRoda, CargaMinRoda, CargaIcada, PesoTrole, PesoTotal ?? 0, Afastamento, Passo ?? 1];
        if (v.Any(x => !double.IsFinite(x) || x < 0) || Altura <= 0 || CargaMaxRoda <= 0 || CargaIcada <= 0 || Passo <= 0 || CargaMinRoda > CargaMaxRoda)
            throw new ProposalException("Ponte rolante: altura, cargas e passo positivos, distância entre rodas e pesos não negativos e carga mínima por roda até a máxima.");
        _ = Mode;
    }
}

/// <summary>
/// Mezanino do <c>gerar_galpao</c> na 1ª nave, junto da parede esquerda, em toda a extensão: largura (m, a partir da parede),
/// altura do piso (m), seção das vigas e, se diferente da do pilar do galpão, dos pilares do mezanino.
/// </summary>
public sealed record Mezanino(double Largura, double Altura, string SecaoViga, string? SecaoPilar = null);
