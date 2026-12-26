using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Interop.Ifc;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Proposta de pilares e vigas pela planta do IFC de arquitetura (<see cref="IfcStructureLayout"/>), como as do assistente:
/// cada barra é um item que o usuário aprova ou recusa, e nada entra no modelo antes disso. Seção e material são os que
/// quem chama escolher (a tela pode trocar depois e o dimensionamento confere).
/// </summary>
public static class IfcStructureProposal
{
    /// <summary>Nome de quem propõe, no registro da sessão.</summary>
    public const string Client = "planta IFC";

    /// <summary>
    /// Operações da proposta: pilares, depois vigas, depois o apoio na base dos pilares mais baixos. Barras que já existem
    /// no modelo (mesmos nós nas duas pontas) ficam fora.
    /// </summary>
    public static IReadOnlyList<ProposalOperation> Operations(ModelDocument d, IfcStructureLayout layout, string column, string beam,
        string material, string support = "engaste")
    {
        bool Exists(Vec3 a, Vec3 b) => DrawEdits.NodeAt(d, a) is { } na && DrawEdits.NodeAt(d, b) is { } nb && d.Members.Values.Any(m =>
            (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id));
        var ops = new List<ProposalOperation>();
        foreach (var c in layout.Columns.Where(c => !Exists(new(c.X, c.Y, c.Bottom), new(c.X, c.Y, c.Top))))
            ops.Add(new AddMemberOp(c.X, c.Y, c.Bottom, c.X, c.Y, c.Top, column, material, Funcao: "pilar"));
        foreach (var b in layout.Beams.Where(b => !Exists(new(b.X1, b.Y1, b.Z), new(b.X2, b.Y2, b.Z))))
            ops.Add(new AddMemberOp(b.X1, b.Y1, b.Z, b.X2, b.Y2, b.Z, beam, material, Funcao: "viga"));
        if (layout.Columns.Count > 0)
        {
            var low = layout.Columns.Min(c => c.Bottom);
            ops.Add(new SetSupportOp(layout.Columns.Where(c => c.Bottom == low).Select(c => new[] { c.X, c.Y, c.Bottom }).ToList(), support));
        }

        return ops;
    }
}
