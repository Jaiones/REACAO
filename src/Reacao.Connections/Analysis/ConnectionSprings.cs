using Reacao.Codes.Nbr;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Connections.Analysis;

/// <summary>
/// Rigidez das ligações de volta ao modelo (roteiro 8.3, ADR 0160): a rigidez inicial S_i de cada ligação vira mola à
/// rotação na ponta da barra apoiada que fica no nó da ligação, na flexão do eixo forte (My com o perfil em pé ou sem
/// eixo informado, Mz com o perfil deitado). Os demais graus da ponta ficam como o usuário deixou.
/// </summary>
public static class ConnectionSprings
{
    /// <summary>Modelo com as molas e as observações para o usuário.</summary>
    /// <param name="Model">Cópia do modelo; o original não muda.</param>
    /// <param name="Notes">Uma linha por ligação: a mola aplicada com a classificação de 6.1.2, ou por que não se aplicou.</param>
    public sealed record Result(StructuralModel Model, IReadOnlyList<string> Notes);

    /// <summary>
    /// Copia o modelo e põe em cada ligação a mola dada por <paramref name="stiffness"/> (S_i em kN·m/rad; nulo deixa a
    /// ponta como está). A reanálise é a análise comum sobre <see cref="Result.Model"/>.
    /// </summary>
    public static Result Apply(StructuralModel model, Func<SteelConnection, double?> stiffness)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(stiffness);
        var copy = ModelFile.FromJson(ModelFile.ToJson(model), out _);
        copy.Connections = model.Connections; // imutáveis: as mesmas, para a tela saber se a ligação mudou depois do cálculo
        foreach (var p in model.LoadPanels)
        {
            copy.SetLoadPanel(p);
        }

        var notes = new List<string>();
        foreach (var c in copy.Connections.OrderBy(c => c.Id))
        {
            var beam = copy.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
            if (beam is null || (beam.Start.Id != c.Node && beam.End.Id != c.Node))
            {
                notes.Add($"Ligação {c.Id}: a barra apoiada {c.SupportedMember} não chega ao nó {c.Node}; sem mola.");
                continue;
            }

            if (stiffness(c) is not { } si)
            {
                notes.Add($"Ligação {c.Id}: sem rigidez calculada; a ponta da barra {beam.Id} ficou como estava.");
                continue;
            }

            if (!(si > 0) || double.IsInfinity(si))
            {
                throw new ArgumentException($"Ligação {c.Id}: S_i precisa ser positiva e finita ({si}).");
            }

            var lying = beam.Section.AxisOnLocalY == SectionAxis.Y;
            EndConnection Spring(EndConnection e) => lying ? e with { Mz = si } : e with { My = si };
            var atStart = beam.Start.Id == c.Node;
            copy.ReplaceMember(beam.WithConnections(
                atStart ? Spring(beam.ConnectionAtStart) : beam.ConnectionAtStart,
                atStart ? beam.ConnectionAtEnd : Spring(beam.ConnectionAtEnd)));

            var inertia = lying ? beam.Section.InertiaZ : beam.Section.InertiaY;
            var rigidity = Nbr8800Connections.Classify(si, beam.Material.ElasticModulus, inertia, beam.Length);
            var kind = rigidity switch
            {
                ConnectionRigidity.Pinned => "rotulada",
                ConnectionRigidity.Rigid => "rígida",
                _ => "semirrígida",
            };
            notes.Add($"Ligação {c.Id}: mola de {si:0.#} kN·m/rad em {(lying ? "Mz" : "My")} na ponta {(atStart ? "inicial" : "final")} da barra {beam.Id} ({kind} por 6.1.2 da NBR 8800).");
        }

        return new Result(copy, notes);
    }
}
