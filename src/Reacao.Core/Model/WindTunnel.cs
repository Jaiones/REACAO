namespace Reacao.Core.Model;

/// <summary>Cp médio de um pano numa direção do túnel virtual e o desvio padrão nas iterações usadas.</summary>
public sealed record WindTunnelPanel(int Panel, double Cp, double StandardDeviation);

/// <summary>Malha do túnel: lado da célula de fundo (m), número de células e nível de refino na superfície.</summary>
public sealed record WindTunnelMesh(double CellSize, int Nx, int Ny, int Nz, int SurfaceLevel);

/// <summary>Velocidades num plano de corte (m e m/s, coordenadas do modelo), já reduzidas pela ponte do OpenFOAM.</summary>
public sealed record WindTunnelPlane(IReadOnlyList<Vector3> Points, IReadOnlyList<Vector3> Velocities);

/// <summary>Cp nas faces da edificação (coordenadas do modelo), já reduzido pela ponte do OpenFOAM.</summary>
public sealed record WindTunnelSurface(IReadOnlyList<Vector3> Points, IReadOnlyList<double> Cp);

/// <summary>
/// Resultado de uma direção do túnel virtual (OpenFOAM, ADR 0230), guardado no arquivo (formato 22, ADR 0246) para não
/// depender da pasta do caso: versão, malha, Vk(h), Cp e σ por pano e os campos da janela do escoamento.
/// </summary>
/// <param name="Direction">Direção do vento (graus a partir de +X, anti-horário visto de +Z), como no 5.1c.</param>
/// <param name="Version">Versão do OpenFOAM que rodou o caso.</param>
/// <param name="ReferenceSpeed">Vk(h) da entrada, na altura de referência (m/s).</param>
public sealed record WindTunnelDirection(double Direction, string Version, double ReferenceSpeed, WindTunnelMesh Mesh, IReadOnlyList<WindTunnelPanel> Panels)
{
    /// <summary>O Cp se estabilizou em todos os panos.</summary>
    public bool Stable { get; init; } = true;

    /// <summary>Mensagens para o memorial.</summary>
    public IReadOnlyList<string>? Messages { get; init; }

    /// <summary>Plano horizontal a meia altura.</summary>
    public WindTunnelPlane? Horizontal { get; init; }

    /// <summary>Plano vertical na linha do vento.</summary>
    public WindTunnelPlane? Vertical { get; init; }

    /// <summary>Cp nas faces da edificação.</summary>
    public WindTunnelSurface? Building { get; init; }

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var what = $"Túnel virtual, direção {Direction:0.##}°";
        var errors = new List<string>();
        if (!double.IsFinite(Direction)) errors.Add($"{what}: direção inválida.");
        if (string.IsNullOrWhiteSpace(Version)) errors.Add($"{what}: falta a versão do OpenFOAM.");
        if (!(ReferenceSpeed > 0) || double.IsInfinity(ReferenceSpeed)) errors.Add($"{what}: Vk(h) precisa ser maior que zero.");
        if (!(Mesh.CellSize > 0) || Mesh.Nx < 1 || Mesh.Ny < 1 || Mesh.Nz < 1 || Mesh.SurfaceLevel < 0) errors.Add($"{what}: malha inválida.");
        if (Panels.GroupBy(p => p.Panel).FirstOrDefault(g => g.Count() > 1) is { } twice) errors.Add($"{what}: pano {twice.Key} repetido.");
        if (Panels.Any(p => !double.IsFinite(p.Cp) || !(p.StandardDeviation >= 0))) errors.Add($"{what}: Cp ou desvio padrão inválido.");
        foreach (var (plane, name) in new[] { (Horizontal, "plano horizontal"), (Vertical, "plano vertical") })
        {
            if (plane is not null && plane.Points.Count != plane.Velocities.Count) errors.Add($"{what}, {name}: pontos e velocidades em número diferente.");
        }

        if (Building is not null && Building.Points.Count != Building.Cp.Count) errors.Add($"{what}, faces: pontos e Cp em número diferente.");
        static bool Finite(Vector3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
        var vectors = new[] { Horizontal, Vertical }.Where(p => p is not null).SelectMany(p => p!.Points.Concat(p.Velocities)).Concat(Building?.Points ?? []);
        if (!vectors.All(Finite) || !(Building?.Cp ?? []).All(double.IsFinite)) errors.Add($"{what}: campo do escoamento com valor não numérico.");
        return errors;
    }
}
