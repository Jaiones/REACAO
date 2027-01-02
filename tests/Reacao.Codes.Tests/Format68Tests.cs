using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>Formato 68 (ADR 0291): correções sem número, uma por arquivo, ao lado do nível.</summary>
public class Format68Tests
{
    [Fact]
    public void Correcoes_sem_numero_vao_e_voltam_e_somem_do_arquivo_quando_nao_ha()
    {
        var m = new StructuralModel { SavedFixLevel = new(150, "1810 1812b") };
        var json = ModelFile.ToJson(m);
        Assert.Contains("\"1812b\"", json);
        Assert.Equal(new SafetyFixLevel(150, "1810 1812b"), ModelFile.FromJson(json).SavedFixLevel);

        // projeto do formato 67, só com o nível: fica com o número dele e sem nenhuma das novas
        var old = ModelFile.ToJson(new StructuralModel { SavedFixLevel = new(150) });
        Assert.DoesNotContain("\"fixes\"", old);
        Assert.Equal(new SafetyFixLevel(150), ModelFile.FromJson(old.Replace("\"format\": 68", "\"format\": 67")).SavedFixLevel);
    }
}
