using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Um modelo pronto da biblioteca para um nó.</summary>
/// <param name="Kind">Tipo pronto.</param>
/// <param name="Fits">Serve no nó (face aceita, cabe na alma da viga e, com cortante, passa na verificação).</param>
/// <param name="Reason">Por que não serve; nulo quando serve.</param>
/// <param name="Utilization">Maior aproveitamento na verificação; nulo sem cortante ou sem verificação.</param>
/// <param name="Connection">A ligação proposta; nula quando o tipo não cabe na face.</param>
public sealed record LibraryOption(ConnectionKind Kind, bool Fits, string? Reason, double? Utilization, SteelConnection? Connection);

/// <summary>
/// Biblioteca de modelos prontos (roteiro 8.7c, ADR 0161): para as barras de um nó, monta cada tipo pronto com os
/// valores iniciais pelos perfis e os ordena pela compatibilidade. Os que servem vêm primeiro, do mais leve (chapa de
/// cisalhamento, cantoneiras, chapa de extremidade) ao mais pesado; com cortante, os que passam vêm primeiro, pelo
/// menor aproveitamento entre os do mesmo peso. A escolha automática é o primeiro da lista.
/// </summary>
public static class ConnectionLibrary
{
    private static readonly ConnectionKind[] Order = { ConnectionKind.ShearPlate, ConnectionKind.DoubleAngle, ConnectionKind.EndPlate };

    /// <summary>Os modelos prontos para a ligação, do mais indicado ao menos.</summary>
    /// <param name="shear">V_Sd (kN) para verificar cada opção; nulo só confere a geometria.</param>
    public static IReadOnlyList<LibraryOption> Options(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face, double? shear = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        var options = new List<LibraryOption>();
        foreach (var kind in Order)
        {
            if (kind == ConnectionKind.EndPlate && face == SupportFace.GirderWeb)
            {
                options.Add(new(kind, false, "chapa de extremidade só em pilar", null, null));
                continue;
            }

            if (kind != ConnectionKind.ShearPlate && model.Members.FirstOrDefault(m => m.Id == supportingMember) is { } column && ConnectionChecks.TubeColumn(column) is not null)
            {
                options.Add(new(kind, false, "no pilar tubular a viga articulada só vai em chapa de cisalhamento", null, null));
                continue;
            }

            if (kind != ConnectionKind.ShearPlate && model.Members.FirstOrDefault(m => m.Id == supportedMember) is { } channel && WebShape.Of(channel) is { Channel: true })
            {
                options.Add(new(kind, false, "a viga U só liga pelas costas da alma, em chapa de cisalhamento", null, null));
                continue;
            }

            SteelConnection c = kind switch
            {
                ConnectionKind.DoubleAngle => ConnectionDefaults.DoubleAngle(model, id, node, supportingMember, supportedMember, face),
                ConnectionKind.EndPlate => ConnectionDefaults.EndPlate(model, id, node, supportingMember, supportedMember, face),
                _ => ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember, face),
            };
            var beam = model.Members.FirstOrDefault(m => m.Id == supportedMember);
            if (beam is not null && ConnectionChecks.WebHeight(model, beam, c) is { } free && ConnectionChecks.Height(c) > free)
            {
                options.Add(new(kind, false, "não cabe na altura da alma da viga", null, c));
                continue;
            }

            if (BeamSkew.Problem(model, c) is { } slanted)
            {
                options.Add(new(kind, false, slanted, null, c));
                continue;
            }

            if (ConnectionChecks.TooWide(model, c) is not null)
            {
                options.Add(new(kind, false, "não cabe entre as mesas do pilar", null, c));
                continue;
            }

            if (shear is not { } v)
            {
                options.Add(new(kind, true, null, null, c));
                continue;
            }

            var (trail, problem) = ConnectionChecks.Check(model, c, v);
            options.Add(trail?.Verdict is { } verdict
                ? new(kind, verdict.Ok, verdict.Ok ? null : "não passa na verificação", verdict.Utilization, c)
                : new(kind, false, problem, null, c));
        }

        // Serve primeiro; entre os que servem, a ordem do mais leve; entre os que não servem, o menor aproveitamento.
        return options
            .OrderBy(o => o.Fits ? 0 : 1)
            .ThenBy(o => o.Fits ? Array.IndexOf(Order, o.Kind) : o.Utilization ?? double.MaxValue)
            .ToList();
    }

    /// <summary>A escolha automática: o primeiro da lista, ou nulo quando nenhum tipo cabe na face.</summary>
    public static SteelConnection? Best(StructuralModel model, int id, int node, int supportingMember, int supportedMember, SupportFace face, double? shear = null) =>
        Options(model, id, node, supportingMember, supportedMember, face, shear).FirstOrDefault(o => o.Connection is not null)?.Connection;
}
