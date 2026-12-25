using Reacao.App.ViewModels;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Conferência rápida antes de calcular (25/12): o que costuma escapar e o núcleo não acusa (nó a menos de 10 mm, ponta
/// solta, pé sem apoio, laje sem carga), cada linha levando ao elemento.
/// </summary>
public sealed class QuickCheckTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Conferencia_acha_o_que_escapa_e_o_clique_leva_ao_elemento()
    {
        await _s.Vm.OpenExampleAsync();
        var vm = _s.Vm;
        var d0 = vm.Session.Document;
        Assert.DoesNotContain(ModelScan.Escapes(d0, _s.L), m => m.Code is "scan.nearNodes" or "scan.baseWithoutSupport" or "scan.unloadedSlabs");

        var any = d0.Members.Values.First();
        var (sec, mat) = (any.Section, any.Material);
        var top = d0.Nodes.Values.MaxBy(n => n.Z)!;
        var z0 = d0.Nodes.Values.Where(n => d0.Supports.ContainsKey(n.Id)).Min(n => n.Z);
        var x1 = d0.Nodes.Values.Max(n => n.X) + 3;

        // Barra que sai 4 mm ao lado do nó do topo (ponto lançado duas vezes) e termina no ar.
        vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(top.X + 0.004, top.Y, top.Z), new Vec3(top.X + 2, top.Y, top.Z), sec, mat));
        // Pilar novo cujo pé ficou sem apoio, no nível da base.
        vm.Session.History.Execute(DrawEdits.AddMember(new Vec3(x1, 0, z0), new Vec3(x1, 0, z0 + 3), sec, mat));
        // Laje sem carga nenhuma.
        vm.Session.History.Execute(PlateEdits.AddPlate([new(x1 + 1, 0, 3), new(x1 + 5, 0, 3), new(x1 + 5, 4, 3), new(x1 + 1, 4, 3)],
            new PlateSpec(0.12, mat, 1)));
        var d = vm.Session.Document;

        var found = ModelScan.Escapes(d, _s.L);
        var near = Assert.Single(found, m => m.Code == "scan.nearNodes");
        Assert.Contains(EntityRef.Node(top.Id), near.Entities);
        Assert.Contains("4 mm", near.Text);
        Assert.Contains(found, m => m.Code == "scan.looseEnds");
        var foot = Assert.Single(found, m => m.Code == "scan.baseWithoutSupport");
        Assert.Equal(z0, d.Nodes[foot.Entities.Single().Number].Z, 6);
        var slab = Assert.Single(found, m => m.Code == "scan.unloadedSlabs");

        // Também no Verificar modelo; e o clique seleciona a laje.
        Assert.Contains(ModelScan.Run(d, _s.L), m => m.Code == "scan.nearNodes");
        vm.SelectEntities(slab.Entities);
        Assert.Equal(d.Plates.Keys.Max(), Assert.Single(vm.Interaction.Selection.Plates));

        // Com carga, a laje sai da lista.
        vm.Session.History.Execute(PlateEdits.AddPlatePressure(d.Plates.Keys.Max(), d.LoadCases[0].Key, -2));
        Assert.DoesNotContain(ModelScan.Escapes(vm.Session.Document, _s.L), m => m.Code == "scan.unloadedSlabs");
    }
}
