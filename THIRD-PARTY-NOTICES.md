# Avisos de componentes de terceiros

O Reação é distribuído sob AGPL-3.0-or-later (ver `LICENSE`). Os componentes abaixo são usados por outras licenças, que continuam valendo para eles.

## Servidor MCP (`Reacao.Mcp`, ADR 0090)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `ModelContextProtocol` | 2.4.0 | Apache-2.0 | SDK oficial do Model Context Protocol para C# (Microsoft e Anthropic) |
| `ModelContextProtocol.Core` | 2.4.0 | Apache-2.0 | Dependência do pacote acima |
| `Microsoft.Extensions.Hosting` | 10.0.14 | MIT | Hospedagem do processo do servidor |

## Máscara DWG (`Reacao.Editor`, ADR 0038)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `ACadSharp` | 3.8.67 | MIT | Leitura de DWG e DXF para a máscara de lançamento e DXF do modelo (6.2) (<https://github.com/DomCR/ACadSharp>) |
| `CSMath` | (com o ACadSharp) | MIT | Dependência do pacote acima |

Os textos completos das licenças estão nos pacotes publicados no NuGet (<https://www.nuget.org>). Ao redistribuir o servidor, mantenha este arquivo e as licenças junto do binário.

## Máscara em PDF vetorial (`Reacao.Editor`, ADR 0095)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `PdfPig` | 0.1.16 | Apache-2.0 | Leitura dos traços e das palavras de PDF vetorial como máscara |

## IFC (`Reacao.Interop`, ADR 0150)

| Pacote (NuGet) | Versão | Licença | Uso |
| --- | --- | --- | --- |
| `GeometryGymIFC_Core` | 26.11.30 | MIT | Leitura e escrita de IFC (modelo analítico) (<https://github.com/GeometryGym/GeometryGymIFC>) |
