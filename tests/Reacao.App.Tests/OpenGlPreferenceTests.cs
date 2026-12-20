using Reacao.App.Settings;
using Reacao.App.Views.Controls;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// GpuView.Allowed é estático e todo Shell o grava ao abrir: os testes que o conferem rodam sozinhos, depois dos que
/// correm em paralelo, para outro teste não trocar o valor no meio.
/// </summary>
[CollectionDefinition(nameof(GpuViewState), DisableParallelization = true)]
public sealed class GpuViewState;

/// <summary>Preferência "Vista OpenGL" (ADR 0020, decisão 2): ligada por padrão, gravada e aplicada a todas as vistas.</summary>
[Collection(nameof(GpuViewState))]
public sealed class OpenGlPreferenceTests
{
    [Fact]
    public void Toggle_saves_the_choice_and_switches_every_view()
    {
        using var s = new Shell();
        Assert.True(s.Vm.UseOpenGl);
        Assert.True(GpuView.Allowed);
        var changes = 0;
        void Count() => changes++;
        GpuView.AllowedChanged += Count;
        try
        {
            s.Vm.ToggleOpenGl();
            Assert.False(GpuView.Allowed);
            Assert.False(s.Store.Load().UseOpenGl);
            Assert.Equal("desligada", s.Vm.OpenGlDetail);
            Assert.Equal(1, changes);

            // Ao abrir de novo, a escolha gravada vale desde o início.
            using var again = new Shell(s.Store.Load());
            Assert.False(GpuView.Allowed);
            again.Vm.ToggleOpenGl();
            Assert.True(GpuView.Allowed);
        }
        finally
        {
            GpuView.AllowedChanged -= Count;
            GpuView.Allowed = true;
        }
    }

    [Fact]
    public void Default_and_round_trip()
    {
        Assert.True(new UserSettings().UseOpenGl);
        Assert.NotEqual(new UserSettings(), new UserSettings { UseOpenGl = false });
    }
}
