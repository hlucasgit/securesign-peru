# Evidencias requeridas — expediente SecureSign SFD 1.0

Qué evidencia ya existe, dónde vive, y qué falta generar para un expediente formal ante INDECOPI (corte verificado al 2026-12-10, commit `ecc19e7`).

## 1. Evidencia que YA existe

| Tipo | Dónde vive | Cobertura |
|---|---|---|
| Narrativa técnica completa, hallazgo por hallazgo, con comandos y salidas reales | `src/backend/RUNBOOK.md` (73 secciones numeradas en §12, hasta 12.73) | Todo el backlog cerrado — cada sección cita comando ejecutado y resultado real, no solo la conclusión |
| Matriz de cumplimiento viva | `docs/08-cumplimiento/matriz-cumplimiento-indecopi.md` | Fuente de trabajo, se actualiza por hallazgo |
| Matriz final consolidada | `docs/09-auditoria-final/matriz-final-cumplimiento.md` | Resumen por dominio, para lectura rápida |
| Registro de hallazgos con severidad y disposición | `docs/09-auditoria-final/hallazgos-finales.md` | Cerrados y abiertos, con dueño de cada uno abierto |
| Pruebas automatizadas | `src/backend/tests/SecureSign.UnitTests/` | 299/299 en verde verificadas al 2026-12-10 (commit `ecc19e7`) |
| SBOM (CycloneDX) | Assets permanentes del Release `securesign-sfd-v1.0.1` + CI (`backend-build-test-migrate` / `release-manifest-firmador`) | Backend corregido (120 componentes reales, RUNBOOK 12.69) + Firmador Local |
| Manifiesto SHA-256 de artefactos publicados | Assets permanentes del Release + job `release-manifest-firmador` | Declara explícitamente si el artefacto está firmado o no |
| Verificaciones en vivo contra infraestructura real (no simulacro) | Citadas dentro de cada sección relevante del RUNBOOK | TSL/CRL real de INDECOPI (12.9/12.17/12.38/12.50/12.52/12.57), DNIe físico real incluida firma PAdES-T/LT/LTA verificada por validador independiente (12.9/12.61/12.70), 3 EC acreditadas reales (12.58), gate de PR (12.59/12.60) |
| Manuales | `docs/08-cumplimiento/manual-usuario-firmador-local.md`, `manual-administrador.md`, `docs/05-integracion/manual-integracion-api.md` | Completos |
| Manuales distribuibles en Word | `docs/08-cumplimiento/manuales-distribuibles/*.docx` | Re-auditados y actualizados contra el código real (RUNBOOK 12.56, 12.71 y 12.72); validación estructural hecha, sin render visual en Word real (limitación de entorno, declarada) |
| Verificador independiente de firma de código | `src/backend/src/Tools/SecureSign.FirmadorLocal/installer/Verificar-FirmaCodigo.ps1`, `docs/07-seguridad/code-signing.md` | Probado en vivo con certificado de prueba real; encontró y corrigió 2 bugs reales del propio script (RUNBOOK 12.64) |
| Preparación para pentest externo | `docs/10-pentest/` | Alcance, modelo de atacante (5 perfiles) y casos de prueba concretos (RUNBOOK 12.66) |
| Empaquetador reproducible del expediente | `scripts/Generar-Expediente.ps1` | Genera `/expediente-securesign/` bajo demanda con `MANIFIESTO.csv` (fecha, versión, SHA-256, responsable, resultado) — RUNBOOK 12.68 |

## 2. Evidencia que falta generar

| Evidencia | Por qué falta | Cómo se genera |
|---|---|---|
| Certificado de firma de código real | Procura, no ingeniería | Ver comparativa de proveedores/costo ya discutida con el usuario (Azure Trusted Signing ~US$120/año, recomendado; alternativas OV/EV con token físico ~US$70–700/año) |
| Binario/instalador FIRMADO con ese certificado, y su verificación (`Get-AuthenticodeSignature` / `Verificar-FirmaCodigo.ps1`) | Depende de lo anterior | Una vez cargado el secreto en CI, el pipeline ya construido (RUNBOOK 12.35) lo hace solo |
| Informe de pentest externo | No contratado | Contratar firma externa usando el alcance ya preparado en `docs/10-pentest/` |
| Evidencia de remediación de hallazgos del pentest | Depende del informe | Se genera después de recibirlo |
| Sincronización `main` → `release/1.0` y corte `securesign-sfd-v1.0.2` con SBOM actualizado | Pendiente de mergear vía PR la remediación SCA (RUNBOOK 12.73) y los commits #22–#26 hacia `release/1.0` | Abrir PR a `main`, verificar 5 checks de CI en verde, sincronizar `release/1.0` vía PR y cortar `securesign-sfd-v1.0.2` para publicar el SBOM sin `ImageSharp` |
| Confirmación de OID de política contra más Entidades de Certificación acreditadas (hoy 3 de N) | Depende de qué certificados reales estén disponibles | Repetir el método de RUNBOOK 12.58 (lectura de certificado, sin PIN) con cada EC nueva que aparezca |

## 3. Trazabilidad (para que un auditor pueda verificar sin confiar a ciegas)

Cada afirmación de este expediente es verificable de forma independiente:
- **Código real**: el repositorio público [`hlucasgit/securesign-peru`](https://github.com/hlucasgit/securesign-peru) — cualquier commit citado en el RUNBOOK es reproducible.
- **CI real**: cada PR desde RUNBOOK 12.59 en adelante pasó por 5 checks de GitHub Actions en verde, visibles en el historial de Actions del repositorio.
- **Pruebas reales**: `dotnet test src/backend/tests/SecureSign.UnitTests` reproduce las 299 pruebas en cualquier máquina con .NET 8.
- **Verificaciones en vivo**: donde el RUNBOOK dice "verificado en vivo contra X real", cita la URL/comando exacto usado — no es una alegación sin respaldo.

## Nota sobre la estructura del expediente físico

Resuelto en RUNBOOK 12.68: la carpeta `/expediente-securesign/` (ignorada por git para no duplicar contenido versionado) se genera bajo demanda con `scripts/Generar-Expediente.ps1 -DescargarSbomDelRelease <tag>`, copiando desde las fuentes reales (`docs/01-10`, `RELEASE_NOTES.md`), corriendo `dotnet test` real y produciendo `MANIFIESTO.csv` con fecha, versión, SHA-256, responsable y resultado por archivo.
