using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Interop.Ifc;

namespace Reacao.App.Services;

/// <summary>
/// Peças das ligações para o IFC físico, pela mesma geometria da janela de ligações (<see cref="ConnectionGeometry"/>):
/// chapas, enrijecedores, perfis adicionais, parafusos, chumbadores e soldas, e o corte de cada barra no nó.
/// </summary>
public static class PhysicalConnections
{
    /// <summary>As ligações do modelo; as que não se montam (barra ou peça faltando) ficam de fora e são contadas.</summary>
    public static (IReadOnlyList<PhysicalConnection> Connections, int Skipped) Of(StructuralModel model)
    {
        var list = new List<PhysicalConnection>();
        var skipped = 0;
        foreach (var c in model.Connections)
        {
            try
            {
                var g = ConnectionOperations.Active(c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
                var ops = g.Operations.ToDictionary(o => o.Id);
                string Name(int id, string fallback) => ops.TryGetValue(id, out var o) && !string.IsNullOrWhiteSpace(o.Name) ? o.Name! : $"{fallback} {id}";
                var pieces = new List<PhysicalPiece>();
                foreach (var s in ConnectionGeometry.Plates(model, g))
                {
                    var (kind, what, steel) = ops[s.Part] switch
                    {
                        PlateOperation p => (PhysicalPieceKind.Plate, "chapa", p.Steel),
                        StiffenerOperation e => (PhysicalPieceKind.Plate, "enrijecedor", e.Steel),
                        ProfileOperation p => (PhysicalPieceKind.Profile, p.Profile, p.Steel),
                        _ => (PhysicalPieceKind.Plate, "chapa", ""),
                    };
                    pieces.Add(new PhysicalPiece(kind, Name(s.Part, what), steel, s.Faces));
                }

                foreach (var s in ConnectionGeometry.Bolts(model, g))
                {
                    var (kind, what, grade) = ops[s.Part] switch
                    {
                        AnchorOperation a => (PhysicalPieceKind.AnchorBolt, "chumbadores", a.Layout.Grade),
                        BoltOperation b => (PhysicalPieceKind.Bolt, "parafusos", b.Layout.Grade),
                        _ => (PhysicalPieceKind.Bolt, "parafusos", ""),
                    };
                    pieces.Add(new PhysicalPiece(kind, Name(s.Part, what), grade, s.Faces));
                }

                foreach (var s in ConnectionGeometry.Welds(model, g))
                    pieces.Add(new PhysicalPiece(PhysicalPieceKind.Weld, Name(s.Part, "solda"), "Solda", s.Faces));

                var members = new[] { g.SupportingMember, g.SupportedMember }.Concat(g.OtherMembers ?? []).Where(id => id != 0).Distinct();
                var cuts = members.Select(id => (id, ConnectionOperations.Start(model, g, id))).Where(x => x.Item2 != 0).ToList();
                list.Add(new PhysicalConnection(c.Id, c.Node, pieces, cuts));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                skipped++;
            }
        }

        return (list, skipped);
    }
}
