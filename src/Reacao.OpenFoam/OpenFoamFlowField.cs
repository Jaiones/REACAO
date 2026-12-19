using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.OpenFoam;

/// <summary>Velocidades amostradas num plano, nos centros das faces do corte, nas coordenadas do modelo (m e m/s).</summary>
public sealed record FlowPlane(string Name, IReadOnlyList<Vector3> Points, IReadOnlyList<Vector3> Velocities);

/// <summary>Cp nos centros das faces da edificação, nas coordenadas do modelo, com a mesma referência do Cp por pano.</summary>
public sealed record SurfacePressure(IReadOnlyList<Vector3> Points, IReadOnlyList<double> Cp);

/// <summary>O que a janela do vento mostra: o plano horizontal a meia altura, o vertical na linha do vento e o Cp nas faces.</summary>
public sealed record FlowField(double Direction, FlowPlane Horizontal, FlowPlane Vertical, SurfacePressure Building);

/// <summary>
/// Lê os campos gravados pelo function object <c>visualizacao</c> do caso (texto <c>raw</c>, no último passo) e os
/// leva de volta às coordenadas do modelo, desfazendo a rotação e a translação do caso. A OpenCFD grava um arquivo por
/// campo (<c>U_planoHorizontal.raw</c>); a Foundation, um por superfície com todos os campos (<c>planoHorizontal.xy</c>).
/// </summary>
public static class OpenFoamFlowField
{
    public const string HorizontalPlane = "planoHorizontal";
    public const string VerticalPlane = "planoVertical";
    public const string Building = "edificacao";

    public static FlowField Read(OpenFoamCase foamCase, string directory)
    {
        ArgumentNullException.ThrowIfNull(foamCase);
        var root = Path.Combine(directory, "postProcessing", "visualizacao");
        var last = Directory.Exists(root)
            ? Directory.EnumerateDirectories(root)
                .Select(d => (Dir: d, Ok: double.TryParse(Path.GetFileName(d), NumberStyles.Float, CultureInfo.InvariantCulture, out var t), Time: t))
                .Where(d => d.Ok).OrderBy(d => d.Time).LastOrDefault().Dir
            : null;
        if (last is null) throw new DirectoryNotFoundException($"O caso não gravou os campos da janela do vento em {root}.");

        var rad = foamCase.Direction * Math.PI / 180;
        var (cos, sin) = (Math.Cos(rad), Math.Sin(rad));
        Vector3 Rotate(double x, double y, double z) => new(x * cos - y * sin, x * sin + y * cos, z);
        Vector3 Point(IReadOnlyDictionary<string, double> r) => Rotate(r["x"], r["y"], r["z"]) + foamCase.Origin;
        Vector3 Velocity(IReadOnlyDictionary<string, double> r) => Rotate(r["U_x"], r["U_y"], r["U_z"]);

        FlowPlane Plane(string name)
        {
            var rows = Rows(last, name);
            return new FlowPlane(name, rows.Select(Point).ToList(), rows.Select(Velocity).ToList());
        }

        var q = 0.5 * foamCase.Inlet.ReferenceSpeed * foamCase.Inlet.ReferenceSpeed;
        var building = Rows(last, Building);
        return new FlowField(foamCase.Direction, Plane(HorizontalPlane), Plane(VerticalPlane),
            new SurfacePressure(building.Select(Point).ToList(), building.Select(r => r["p"] / q).ToList()));
    }

    // Junta, linha a linha, as colunas de todos os arquivos da superfície; o cabeçalho é a última linha com #.
    internal static List<Dictionary<string, double>> Rows(string directory, string surface)
    {
        var files = Directory.EnumerateFiles(directory)
            .Where(f => Path.GetFileNameWithoutExtension(f) is var n && (n == surface || n.EndsWith("_" + surface, StringComparison.Ordinal)))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        if (files.Count == 0) throw new FileNotFoundException($"Superfície {surface} não gravada.", Path.Combine(directory, surface));
        List<Dictionary<string, double>>? rows = null;
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            var header = lines.LastOrDefault(l => l.StartsWith('#'))?.TrimStart('#')
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(c => c.StartsWith("face_", StringComparison.Ordinal) ? c[5..] : c).ToArray()
                ?? throw new InvalidDataException($"Sem cabeçalho em {file}.");
            var data = lines.Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
            rows ??= data.Select(_ => new Dictionary<string, double>()).ToList();
            if (rows.Count != data.Count) throw new InvalidDataException($"{file} tem {data.Count} linhas; as outras da superfície, {rows.Count}.");
            for (var i = 0; i < data.Count; i++)
            {
                var values = data[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                for (var c = 0; c < header.Length && c < values.Length; c++)
                    rows[i][header[c]] = double.Parse(values[c], CultureInfo.InvariantCulture);
            }
        }

        return rows!;
    }
}
