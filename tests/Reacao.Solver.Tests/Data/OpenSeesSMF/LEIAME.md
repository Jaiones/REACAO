# Origem dos dados

Modelos convertidos dos pórticos especiais de aço (SMF) de A. Elkady e D. G. Lignos,
https://github.com/amaelkady/OpenSEES_Models_SMF (licença GPL-3.0, compatível com a AGPL-3.0 deste projeto).
Referências: Elkady e Lignos, Earthquake Eng. Struct. Dyn. 43(13), 2014, e 44(8), 2015.

Cada `.json` traz nós, barras (EI' com molas ou trechos rígidos nas pontas), apoios, massas, igualdades de Ux e os
autovalores calculados pelo próprio OpenSees (OpenSeesPy 3.8) no arquivo `.tcl` original. Unidades: kip, polegada,
segundo. Gerados com `tools/opensees-smf`.
