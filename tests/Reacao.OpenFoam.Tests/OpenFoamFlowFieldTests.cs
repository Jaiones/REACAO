using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>Campos da janela do vento: leitura nos dois formatos e volta às coordenadas do modelo.</summary>
public class OpenFoamFlowFieldTests
{
    private static string Folder(params (string Name, string Text)[] files)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-campos-" + Guid.NewGuid().ToString("N"));
        foreach (var time in new[] { "0", "300" })
        {
            var d = Path.Combine(dir, "postProcessing", "visualizacao", time);
            Directory.CreateDirectory(d);
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(d, name), time == "0" ? text.Replace("10 0 0", "0 0 0") : text);
        }

        return dir;
    }

    /// <summary>
    /// Vento a 90° (caso girado de −90°): a velocidade (10, 0, 0) do caso volta como (0, 10, 0) no modelo, e o ponto
    /// (1, 0, 4) do caso como origem + (0, 1, 4). p = ½·Vk(h)² vira Cp = 1.
    /// </summary>
    [Fact]
    public void Reads_OpenCFD_files_and_rotates_back()
    {
        var c = OpenFoamCaseTests.Build(90);
        var q = 0.5 * c.Inlet.ReferenceSpeed * c.Inlet.ReferenceSpeed;
        var p = q.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var dir = Folder(
            ("U_planoHorizontal.raw", "# U  FACE_DATA 1\n# x y z  U_x U_y U_z\n1 0 4 10 0 0\n"),
            ("p_planoHorizontal.raw", "# p  FACE_DATA 1\n# x y z  p\n1 0 4 0\n"),
            ("U_planoVertical.raw", "# U  FACE_DATA 1\n# x y z  U_x U_y U_z\n1 0 4 10 0 0\n"),
            ("U_edificacao.raw", "# U  FACE_DATA 1\n# x y z  U_x U_y U_z\n-10 0 3 0 0 0\n"),
            ("p_edificacao.raw", $"# p  FACE_DATA 1\n# x y z  p\n-10 0 3 {p}\n"));
        try
        {
            var f = OpenFoamFlowField.Read(c, dir);
            Assert.Equal(90, f.Direction);
            AssertNear(new Vector3(0, 10, 0), f.Horizontal.Velocities[0]);
            AssertNear(c.Origin + new Vector3(0, 1, 4), f.Horizontal.Points[0]);
            AssertNear(c.Origin + new Vector3(0, -10, 3), f.Building.Points[0]);
            Assert.Equal(1, f.Building.Cp[0], 12);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Reads_Foundation_files_with_all_fields_together()
    {
        var c = OpenFoamCaseTests.Build(0, OpenFoamLine.Foundation);
        const string header = "#        face_x          face_y          face_z             U_x             U_y             U_z               p\n";
        var dir = Folder(
            ("planoHorizontal.xy", header + "1 2 4 10 0 0 0\n5 6 4 9 1 0 0\n"),
            ("planoVertical.xy", header + "1 0 4 10 0 0 0\n"),
            ("edificacao.xy", header + "-20 0 3 0 0 0 -100\n"));
        try
        {
            var f = OpenFoamFlowField.Read(c, dir);
            Assert.Equal(2, f.Horizontal.Points.Count);
            AssertNear(new Vector3(9, 1, 0), f.Horizontal.Velocities[1]);
            AssertNear(c.Origin + new Vector3(5, 6, 4), f.Horizontal.Points[1]);
            Assert.True(f.Building.Cp[0] < 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Case_asks_for_the_fields_in_each_dialect()
    {
        var esi = OpenFoamCaseTests.Build(0).Files["system/controlDict"];
        Assert.Contains("planoHorizontal { type cuttingPlane; point (0 0 4);", esi);
        Assert.Contains("libs (sampling);", esi);
        var org = OpenFoamCaseTests.Build(0, OpenFoamLine.Foundation).Files["system/controlDict"];
        Assert.Contains("planoHorizontal { type cutPlane; planeType pointAndNormal; point (0 0 4);", org);
    }

    private static void AssertNear(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, 9);
        Assert.Equal(expected.Y, actual.Y, 9);
        Assert.Equal(expected.Z, actual.Z, 9);
    }
}
