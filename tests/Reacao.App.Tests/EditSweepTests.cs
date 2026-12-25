using System.Reflection;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Varredura das edições sobre o modelo com todas as listas preenchidas (<see cref="FileRoundTripAuditTests.Full"/>):
/// dividir, juntar nós, mover, copiar, espelhar, matriz, apagar barra/nó/laje/pano e as propostas do assistente.
/// Depois de cada uma: nada fica apontando para o que não existe, o arquivo reabre igual, e desfazer e refazer voltam
/// ao modelo byte a byte.
/// </summary>
public sealed class EditSweepTests
{
    internal static List<string> Dangling(ModelDocument d)
    {
        var bad = new List<string>();
        void M(string where, int id) { if (id > 0 && !d.Members.ContainsKey(id)) bad.Add($"{where}: barra {id}"); }
        void N(string where, int id) { if (!d.Nodes.ContainsKey(id)) bad.Add($"{where}: nó {id}"); }
        foreach (var c in d.Connections)
        {
            N($"ligação {c.Id}", c.Node);
            M($"ligação {c.Id}", c.SupportingMember); M($"ligação {c.Id}", c.SupportedMember);
            if (c is GenericConnection g) foreach (var x in g.OtherMembers ?? []) M($"ligação {c.Id}", x);
            foreach (var x in new[] { c.SupportingMember, c.SupportedMember }.Where(d.Members.ContainsKey))
                if (!d.Nodes.ContainsKey(c.Node) || !ModelEdits.Passes(d.Members[x], d.Nodes[c.Node])) bad.Add($"ligação {c.Id}: barra {x} fora do nó {c.Node}");
        }
        foreach (var g in d.MemberGroups) foreach (var x in g.Members) M($"grupo {g.Name}", x);
        foreach (var g in d.Pieces) foreach (var x in g.Members) M($"peça {g.Name}", x);
        foreach (var g in d.DeflectionGroups) foreach (var x in g.Members) M($"flecha {g.Name}", x);
        foreach (var p in d.BracingPairs) { M("par", p.MemberA); M("par", p.MemberB); }
        foreach (var r in d.Reinforcements) M("armadura", r.Member);
        foreach (var r in d.TimberBuiltUps) M("madeira", r.Member);
        foreach (var j in d.TimberJoints) { N($"junta {j.Id}", j.Node); foreach (var x in j.Members) M($"junta {j.Id}", x); }
        foreach (var f in d.Foundations) foreach (var n in f.Nodes) N($"fundação {f.Id}", n);
        foreach (var g in d.PileGroups) foreach (var n in g.Nodes) N($"estacas {g.Id}", n);
        foreach (var p in d.LoadPanels.Values) foreach (var x in p.Members ?? []) M($"pano {p.Id}", x);
        foreach (var r in d.SlabReinforcements) if (!d.Plates.ContainsKey(r.Plate)) bad.Add($"armadura de laje: laje {r.Plate}");
        if (d.Wind?.DominantOpening is { } op && !d.LoadPanels.ContainsKey(op.Panel)) bad.Add($"abertura dominante: pano {op.Panel}");
        foreach (var t in d.WindTunnel) foreach (var r in t.Panels ?? []) if (!d.LoadPanels.ContainsKey(r.Panel)) bad.Add($"túnel: pano {r.Panel}");
        foreach (var ((target, id), _) in d.LayerAssignments)
        {
            var ok = target switch
            {
                LayerTarget.Node => d.Nodes.ContainsKey(id), LayerTarget.Member => d.Members.ContainsKey(id),
                LayerTarget.Plate => d.Plates.ContainsKey(id), LayerTarget.LoadPanel => d.LoadPanels.ContainsKey(id),
                LayerTarget.Shell => d.Shells.ContainsKey(id), _ => d.Supports.ContainsKey(id),
            };
            if (!ok) bad.Add($"camada: {target} {id}");
        }
        foreach (var c in d.LoadCases)
            foreach (var l in c.Loads)
                foreach (var p in l.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    var v = p.GetValue(l);
                    if (v is Member m && (!d.Members.TryGetValue(m.Id, out var mm) || mm.Start.Id != m.Start.Id || mm.End.Id != m.End.Id)) bad.Add($"carga {l.GetType().Name}: barra {m.Id}");
                    if (v is Node n && !d.Nodes.ContainsKey(n.Id)) bad.Add($"carga {l.GetType().Name}: nó {n.Id}");
                    if (v is ShellElement s && !d.Shells.ContainsKey(s.Id)) bad.Add($"carga: casca {s.Id}");
                    if (p.Name == "Plate" && v is int pl && !d.Plates.ContainsKey(pl)) bad.Add($"carga: laje {pl}");
                    if (p.Name == "Panel" && v is int pa && !d.LoadPanels.ContainsKey(pa)) bad.Add($"carga: pano {pa}");
                }
        return bad;
    }

    private static string Json(ModelDocument d) => ModelFile.ToJson(ModelBridge.ToModel(d));

    [Fact]
    public void Every_edit_leaves_no_dangling_reference_and_undo_redo_return_byte_for_byte()
    {
        var m = FileRoundTripAuditTests.Full();
        var doc = ModelBridge.FromModel(m);
        var fails = new List<string>();
        Assert.Empty(Dangling(doc));
        var col = doc.Members[m.Reinforcements[0].Member];
        var mid = new Vec3((col.Start.X + col.End.X) / 2, (col.Start.Y + col.End.Y) / 2, (col.Start.Z + col.End.Z) / 2);
        var top = col.End;
        var other = doc.Nodes.Values.First(n => n.Id != top.Id && !doc.Members.Values.Any(x => (x.Start.Id == n.Id && x.End.Id == top.Id) || (x.End.Id == n.Id && x.Start.Id == top.Id)) && doc.Connections.Any(c => c.Node == n.Id));
        var all = SelectionSet.Empty with { Members = [.. doc.Members.Keys], Nodes = [.. doc.Nodes.Keys], Plates = [.. doc.Plates.Keys], Panels = [.. doc.LoadPanels.Keys], Shells = [.. doc.Shells.Keys] };
        var edits = new List<(string, EditCommand)>
        {
            ("dividir", DrawEdits.AddMember(mid + new Vec3(-1, 0, 0), mid + new Vec3(1, 0, 0), col.Section, col.Material, nodeAtCrossings: true)),
            ("juntar nó", DrawEdits.Move(SelectionSet.Empty with { Nodes = [top.Id] }, new Vec3(other.X - top.X, other.Y - top.Y, other.Z - top.Z))),
            ("mover tudo", DrawEdits.Move(all, new Vec3(1, 2, 3))),
            ("copiar tudo", DrawEdits.Copy(all, new Vec3(0, 200, 0))),
            ("espelhar tudo", DrawEdits.Mirror(all, new Vec3(300, 0, 0), new Vec3(1, 0, 0))),
            ("matriz", DrawEdits.Array(all, new Vec3(0, 0, 100), 2)),
            ("apagar tudo", ModelEdits.DeleteSelection(all)),
        };
        foreach (var id in m.Connections.SelectMany(c => new[] { c.SupportingMember, c.SupportedMember }).Concat(m.Reinforcements.Select(r => r.Member)).Concat(m.Pieces.SelectMany(p => p.Members)).Concat(m.DeflectionGroups.SelectMany(p => p.Members)).Concat(m.LoadPanels.SelectMany(p => p.Members ?? [])).Where(x => x > 0).Distinct().Take(60))
            edits.Add(($"apagar barra {id}", ModelEdits.DeleteMembers([id])));
        foreach (var id in m.Connections.Select(c => c.Node).Concat(m.Foundations.SelectMany(f => f.Nodes)).Concat(m.TimberJoints.Select(j => j.Node)).Concat(m.PileGroups.SelectMany(g => g.Nodes)).Distinct().Take(30))
            edits.Add(($"apagar nó {id}", ModelEdits.DeleteNodes([id])));
        foreach (var id in doc.Plates.Keys) edits.Add(($"apagar laje {id}", PlateEdits.DeletePlates([id])));
        foreach (var id in doc.LoadPanels.Keys) edits.Add(($"apagar pano {id}", PanelEdits.Delete(id)));

        // Propostas do assistente (MCP): aprovadas pela mesma porta da tela.
        var beam = doc.Members.Values.First(x => x.Design?.Role == MemberRole.Beam);
        var used = m.Connections.Select(c => c.SupportedMember).First(x => x > 0);
        var ops = new List<(string, ProposalOperation)>
        {
            ("IA: trocar seção", new AlterMembersOp([used, beam.Id], Secao: col.Section.Name)),
            ("IA: mover nó", new SetNodeOp(top.Id, top.X + 0.5, top.Y, top.Z)),
            ("IA: barra cruzando", new AddMemberOp(mid.X - 1, mid.Y, mid.Z, mid.X + 1, mid.Y, mid.Z, col.Section.Name, col.Material.Name)),
            ("IA: grupo", new MemberGroupOp("G-IA", [used, .. doc.Members.Keys.Where(x => x != used).Take(2)])),
        };
        foreach (var (name, op) in ops)
        {
            try
            {
                var proposal = Proposal.Create(doc, "teste", name, [op]);
                edits.Add((name, new EditCommand(name, d => proposal.Preview)));
            }
            catch (Exception e) { fails.Add($"{name}: {e.Message}"); }
        }

        foreach (var (name, edit) in edits)
        {
            var h = new DocumentHistory(doc);
            var before = Json(h.Current);
            string after;
            try
            {
                h.Execute(edit);
                after = Json(h.Current);
            }
            catch (Exception e) { fails.Add($"{name}: {e.GetType().Name}: {e.Message}"); continue; }
            if (after == before)
                fails.Add($"{name}: não mudou nada");
            fails.AddRange(Dangling(h.Current).Take(3).Select(b => $"{name}: {b}"));
            try { if (ModelFile.ToJson(ModelFile.FromJson(after)) != after) fails.Add($"{name}: reabrir muda"); }
            catch (Exception e) { fails.Add($"{name}: não reabre: {e.Message}"); }
            h.Undo();
            if (Json(h.Current) != before) fails.Add($"{name}: desfazer não volta");
            h.Redo();
            if (Json(h.Current) != after) fails.Add($"{name}: refazer não volta");
        }
        Assert.Empty(fails);
    }

    [Fact]
    public void Merging_a_node_hands_its_connections_to_the_node_that_stays()
    {
        var m = FileRoundTripAuditTests.Full();
        var doc = ModelBridge.FromModel(m);
        var gone = doc.Nodes[doc.Connections[0].Node];
        var moved = doc.Connections.Where(x => x.Node == gone.Id).Select(x => x.Id).ToList();
        var stay = doc.Nodes.Values.First(n => n.Id != gone.Id && !doc.Connections.Any(x => x.Node == n.Id)
            && !doc.Members.Values.Any(x => (x.Start.Id == n.Id || x.End.Id == n.Id) && (x.Start.Id == gone.Id || x.End.Id == gone.Id)));
        var h = new DocumentHistory(doc);
        h.Execute(DrawEdits.Move(SelectionSet.Empty with { Nodes = [gone.Id] }, new Vec3(stay.X - gone.X, stay.Y - gone.Y, stay.Z - gone.Z)));
        Assert.False(h.Current.Nodes.ContainsKey(gone.Id));
        Assert.All(moved, id => Assert.Contains(h.Current.Connections, x => x.Id == id && x.Node == stay.Id));
    }
}
