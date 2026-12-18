# SecureSign SFD 1.0.3 — Release Candidate

**Fecha**: 2026-12-17
**Tag**: `securesign-sfd-v1.0.3`
**Repositorio**: [hlucasgit/securesign-peru](https://github.com/hlucasgit/securesign-peru)
**Rama base**: `release/1.0` (sincronizada con `main`)
**Pruebas**: 303/303 unitarias en verde
**Alcance de acreditación**: SecureSign SFD 1.0 — firma PAdES de usuario final mediante certificados en DNIe/token PKCS#11 (y certificado de archivo `.pfx`/`.p12` local), con la clave privada bajo control exclusivo del firmante (CAdES/XAdES independientes, SVA propio, firma remota centralizada y agente automatizado quedan fuera de este alcance v1.0).

Detalle completo, hallazgo por hallazgo con comandos y salidas reales: [`src/backend/RUNBOOK.md`](src/backend/RUNBOOK.md) (74 secciones en §12). Estado de cumplimiento consolidado: [`docs/09-auditoria-final/matriz-final-cumplimiento.md`](docs/09-auditoria-final/matriz-final-cumplimiento.md) — 48/56 controles CUMPLE, 3 PARCIAL, 4 PENDIENTE, 1 NO APLICA.

## Qué cambió desde 1.0.2

Esta versión incorpora la validación de interoperabilidad real en verde ante la **Plataforma Nacional de Firma Digital — Firma Perú 1.1.0 (`gob.pe`, EU DSS 5.11.1)**, el sello visual embebido dentro del propio `/Sig` PAdES y la reducción de peso del PDF firmado (RUNBOOK 12.74):

- **Cumplimiento estricto ISO 32000-1 / ETSI EN 319 142-1 validado en Firma Perú (`gob.pe`)**:
  - `/ByteRange` corregido para excluir `<` y `>` de `/Contents` (ISO 32000-1 §12.8.1).
  - Salto de línea `\n` garantizado tras `%%EOF` en todas las revisiones incrementales (evita `%%EOF15 0 obj` en parsers estrictos).
  - `CmsBuilder` actualizado con `id-aa-signingCertificateV2` (`ESSCertIDv2` SHA-256) y sin `signing-time` en `SignedAttributes` (ETSI EN 319 142-1 §6.3).
  - Verificado en vivo con DNIe físico (`FIR`) en el Validador oficial de Firma Perú (`gob.pe`): **`Resultado válido ✓` (`PAdES_BASELINE_T`)**.
- **Reducción de peso PAdES-LT (37,9 MB → 80,6 KB)**: en `/DSS` se embebe la respuesta OCSP firmada (~2 KB) cuando está disponible (dejando la CRL solo como respaldo) y se comprimen los streams con `/Filter /FlateDecode`.
- **Sello visual configurable embebido dentro del widget `/Sig` PAdES**: nuevo `AparienciaFirmaVisual` (100 % administrado, sin dependencias externas) con imagen PNG (con transparencia `/SMask`) o JPEG al lado izquierdo escalada al ancho/alto configurado, datos del firmante a la derecha y posición/página/motivo configurables en primera firma y cofirmas incrementales.
- **Límite de 100 MB en Gateway y Validador PAdES**: protege contra CRLs grandes sin rechazo de Kestrel.
- **Pruebas automatizadas**: 4 pruebas nuevas (`AparienciaFirmaVisualTests`), total **303/303 en verde**.

## Qué cambió desde 1.0.1

Esta versión consolida en `release/1.0` todas las correcciones reales verificadas tras el corte `securesign-sfd-v1.0.1`:

- **SBOM del backend corregido (RUNBOOK 12.69)**: `dotnet-CycloneDX` en Linux publicaba `sbom-backend-bom.json` vacío por rutas `\` en `SecureSign.Backend.slnf`. Corregido y verificado con inventario real de dependencias en CI.
- **PAdES-T/LT/LTA verificado en vivo con DNIe físico real (RUNBOOK 12.70)**: se descubrió y corrigió un descarte silencioso del PDF firmado al exceder el límite de 30 MB de Kestrel por la CRL real de RENIEC (~25 MB); `[RequestSizeLimit(100MB)]` agregado en Documentos y Firma, con los 3 niveles (T/LT/LTA) confirmados por el validador independiente sin consultar red para LT.
- **Re-auditoría de documentación y manuales `.docx` (RUNBOOK 12.71)**: revisados línea por línea `docs/02-04/06` y ambos manuales Word distribuibles contra el código real.
- **Soporte de certificados de archivo `.pfx`/`.p12` en Firmador Local (RUNBOOK 12.72)**: vía `SECURESIGN_PFX_PATH` con `EphemeralKeySet`, coexistiendo con tokens PKCS#11/DNIe.
- **Remediación SCA 2026-12-10 (RUNBOOK 12.73)**: migración de `PdfSharpCore` a `PDFsharp` `6.2.4` (MIT, eliminando `SixLabors.ImageSharp`) + actualización de `System.Security.Cryptography.Xml` (`8.0.5`) y `.Pkcs` (`8.0.2`). 0 paquetes vulnerables en los 36 proyectos del backend y el Firmador Local, 0 advertencias de compilación y 299/299 pruebas unitarias en verde en Windows y Ubuntu.

## Qué cambió desde 1.0.0

El tag `securesign-sfd-v1.0.0` se cortó antes de la fase de auditoría final (informe de trabajo del 30/09/2026, 8 agentes). Esta versión incorpora ese trabajo completo:

- **Auditoría final consolidada** (`docs/09-auditoria-final/`): matriz, hallazgos y evidencias requeridas en un solo lugar, cruzando los dos informes de preauditoría más lo encontrado por el propio equipo.
- **Corrección de una vulnerabilidad SSRF real**: `POST /api/validador/pdf` (público, sin token) seguía URLs declaradas dentro de un certificado (AIA/CRL) sin validar — podía apuntar a metadata de nube o a la red interna. Cerrado con `GuardiaSsrf`, probado contra un socket real.
- **Confirmación en vivo de política de certificado contra 3 Entidades de Certificación acreditadas reales** (RENIEC, LLAMA.PE, CAMERFIRMA PERÚ) — cada una con su propio OID, confirmado leyendo certificados reales, no supuesto.
- **Gate de pull request obligatorio** en `main`/`release/*` — 5 checks de CI en verde antes de mergear, sin bypass ni para el propietario.
- **Verificador independiente de firma de código** (`Verificar-FirmaCodigo.ps1`) — para que un tercero confirme una firma Authenticode ya distribuida sin conocer quién firmó.
- **Evidencia permanente por release**: SBOM, manifiesto SHA-256 e instalador ahora se adjuntan como assets del propio Release de GitHub (no solo como artefacto de CI con retención de 90 días).
- **Preparación completa para pentest externo** (`docs/10-pentest/`): modelo de atacante, alcance, y casos de prueba concretos marcados honestamente como probados/mitigados-por-diseño/pendientes.
- **Atajos planos en los 3 SDK** (.NET/JS/Python) sobre la API ya agrupada por recurso, sin tocar lo existente.
- **Expediente para INDECOPI generado bajo demanda** (`scripts/Generar-Expediente.ps1`) — 10 carpetas con evidencia real, catalogada con fecha/versión/hash/responsable.

## Motor de confianza IOFE

- Cadena X.509, vigencia, CRL y OCSP con verificación criptográfica real de la firma antes de confiar en el resultado.
- TSL de INDECOPI con firma XAdES verificada y activada (fail-closed al arrancar); revocación del propio certificado que firma la TSL.
- Actualización segura de la TSL con recarga en caliente sin reiniciar el servicio.

## Firma y validación (PAdES)

- Firma PAdES-B/T/LT/LTA real, incluida multifirma incremental (20 firmas sucesivas verificadas) sin invalidar firmas previas.
- Validador independiente (`POST /api/validador/pdf`) que no reutiliza el código que genera la firma.
- Firma real con DNIe físico (PKCS#11), verificada de punta a punta contra hardware, repetida contra esta plataforma actual.

## Seguridad

- JWT RS256 con el Gateway como único firmante; ningún servicio downstream puede forjar el token de otro.
- Rate limiting, CORS cerrado por defecto, cabeceras de seguridad del borde.
- Secret scanning, SAST, SCA y SBOM en cada build de CI.

## Operación

- 7 servicios, PostgreSQL real, Docker Compose, pipeline CI/CD separado Linux/Windows.

## Qué falta para el cierre completo (fuera del control de ingeniería)

| Pendiente | Bloqueado por |
|---|---|
| Firma Authenticode real del `.exe`/`.msi` | Compra de certificado de firma de código — el pipeline y el verificador independiente ya están listos y probados |
| Pentest externo | Contratación de una firma de seguridad — el alcance, modelo de atacante y casos de prueba ya están listos (`docs/10-pentest/`) |
| Vault de secretos con rotación/auditoría | Decisión de arquitectura pendiente (Azure Key Vault / HashiCorp / AWS) |

Detalle completo, con severidad y siguiente paso: [`docs/09-auditoria-final/hallazgos-finales.md`](docs/09-auditoria-final/hallazgos-finales.md).

## Verificación de integridad

SBOM, manifiesto SHA-256 e instalador se adjuntan como assets permanentes de este Release (no solo como artefacto de CI de 90 días) — ver la pestaña Releases del repositorio para los hashes reales de este tag.
