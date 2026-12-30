# Achicar PDF

<p align="center">
  <a href="https://franxc.com/achicar-pdf/">
    <picture>
      <source media="(prefers-reduced-motion: reduce)" srcset="assets/achicar-pdf-prensa-quieta.png">
      <img src="assets/achicar-pdf-prensa.webp" alt="Un fajo de hojas no entra en el buzón. Una prensa lo aprieta, y entra.">
    </picture>
  </a>
</p>

<p align="center">
  <a href="https://github.com/franciscoxc/achicar-pdf/releases/latest/download/Achicar.PDF.x64.exe"><img src="https://img.shields.io/badge/Descargar-Achicar%20PDF%20para%20Windows-0A84FF?style=for-the-badge" alt="Descargar Achicar PDF para Windows"></a>
</p>

**In English:** Achicar PDF is a free, open source PDF compressor for Windows. Once it's set up, it works offline: your files never leave your PC.

Type the maximum size you need, in MB, and drop in your scanned PDFs. It finds the best quality that fits.

The window is in Spanish, with very little to read. [Download for Windows](https://github.com/franciscoxc/achicar-pdf/releases/latest/download/Achicar.PDF.x64.exe) · [More in English](https://franxc.com/en/achicar-pdf/)

Achicar PDF es una app simple para Windows que reduce PDFs escaneados usando
Ghostscript. Está pensada para tirar un PDF, decir cuánto puede pesar como
máximo y guardar el resultado en la misma carpeta del original.

**[⬇ Descargar Achicar PDF 1.4 para Windows x64](https://github.com/franciscoxc/achicar-pdf/releases/download/v1.4/Achicar.PDF.x64.exe)** · [ARM64](https://github.com/franciscoxc/achicar-pdf/releases/download/v1.4/Achicar.PDF.arm.exe) · [Página de la app en franxc.com](https://franxc.com/achicar-pdf/)

<img src="assets/achicar-pdf-screenshot.png" alt="Achicar PDF con el diseño de Windows 11, listo para recibir un PDF, con tamaño máximo de 10 MB" width="300">
<img src="assets/achicar-pdf-resultado.png" alt="Achicar PDF después de achicar un escaneo de 4,7 MB a 973 KB, con el botón mostrar ahora" width="300">

## Descargar

La última versión está en la página de releases:

- [Achicar.PDF.x64.exe](https://github.com/franciscoxc/achicar-pdf/releases/latest/download/Achicar.PDF.x64.exe): Windows x64.
- [Achicar.PDF.arm.exe](https://github.com/franciscoxc/achicar-pdf/releases/latest/download/Achicar.PDF.arm.exe): Windows ARM64.

Los SHA-256 de cada versión están en las notas de su release. Como el `.exe` no
está firmado, Windows puede mostrar "Windows protegió tu PC": toca
`Más información` y luego `Ejecutar de todas formas`.

## Actualizaciones

Al abrirse, la app busca en silencio si hay una versión nueva; la flecha
circular de la esquina busca a mano. Si hay una, la descarga, verifica su
huella SHA-256 contra la que publica GitHub y el botón pasa a
`Reiniciar para actualizar`. Si el programa está en una carpeta que no deja
escribir (como Archivos de programa), abre la página de descarga.

## Cómo se usa

1. Abre `Achicar PDF`.
2. Si Ghostscript no está instalado (o tienes una versión vieja con fallas de
   seguridad), la app te ofrece instalarlo. Descarga el instalador oficial de
   Artifex, comprueba su firma digital y lo abre: Windows pide permiso y después
   se aprieta `Next`, `I Agree`, `Install` y `Finish`. Artifex no permite
   instalarlo en silencio.
3. Escribe el tamaño máximo que necesitas, en MB enteros, o usa los atajos
   `email 10` y `portal 2`. La app recuerda el último tamaño. Si prefieres elegir
   la calidad, toca el modo manual.
4. Tira uno o varios PDF (o una carpeta) al recuadro, o haz clic para buscar uno.
5. El recuadro muestra en rojo cuánto se ahorró, y `mostrar ahora` abre la
   carpeta con el PDF achicado seleccionado. Si tiraste varios, te dice cuáles
   quedaron igual y por qué.

También puedes arrastrar PDFs sobre el ícono del `.exe` o usar
`Enviar a → Achicar PDF` en el menú del botón derecho del Explorador: la app
agrega ese atajo sola al abrirse.

El resultado se guarda junto al original (o en Documentos, si esa carpeta no
deja escribir). El nombre indica el PPI usado y si quedó en Color o en Gris.

## Modos

- **Inteligente** (con tamaño máximo): primero prueba sin bajar la resolución; si
  no entra, busca el PPI más alto que entra, entre 50 y 300. Si ni a 50 PPI en
  color entra, prueba en gris.
- **Manual** (sin tamaño máximo): `Pequeño` (75 PPI), `Normal` (100 PPI) o
  `Más calidad` (150 PPI), con la opción `Quitar color`.

Si el resultado pesa más que el original, no guarda nada. Si el PDF tiene firma
digital, avisa antes, porque al achicarlo la firma deja de ser válida.

## Ghostscript

Achicar PDF no incluye Ghostscript dentro del ejecutable. Si falta, descarga el
instalador oficial desde:

https://github.com/ArtifexSoftware/ghostpdl-downloads/releases

Ghostscript es un componente externo publicado por Artifex bajo licencia AGPL o
licencia comercial. Más información:

https://ghostscript.com/releases/gsdnld.html

## Detalles técnicos

- No usa `PDFSETTINGS=/ebook`; la compresión queda definida por parámetros explícitos.
- Siempre usa deduplicación de imágenes, compresión/subset de fuentes y object streams PDF 1.5.
- El umbral de reducción es 1.0: un escaneo de 200 PPI pedido a 150 queda en 150
  (con el valor por defecto de Ghostscript, 1.5, quedaba intacto).
- El modo inteligente corre la primera ronda en paralelo (sin reducir, 50 y 150 PPI)
  y estima el resto con la curva tamaño/PPI: unas 3 rondas en vez de 7.
- 1 MB = 1.000.000 bytes, el límite más estricto que usan los portales.
- Los intentos van a una carpeta propia en `%TEMP%` que se borra al terminar.

## Compilar

Requisitos: .NET 10 SDK. Desde `win-pdf-achicador`, en Windows:

```bat
build-windows.bat
```

O con PowerShell:

```powershell
.\build-windows.ps1
```

Los ejecutables quedan en `publish\win-x64\Achicar PDF.exe` y
`publish\win-arm64\Achicar PDF.exe`.

Desde macOS o Linux también compila (no se puede ejecutar ahí):

```sh
dotnet publish "win-pdf-achicador/Achicar PDF.csproj" -c Release -r win-x64 -p:EnableWindowsTargeting=true
```

Las pruebas del motor corren en cualquier sistema con Ghostscript instalado:

```sh
dotnet test tests
```

## Publicar una versión

GitHub Actions compila y prueba en Windows en cada push. Para publicar:

1. Escribe `RELEASE_NOTES_v1.2.md` (sin checksums).
2. `git tag v1.2 && git push origin v1.2`.

El workflow crea el release con los dos `.exe` y agrega los SHA-256 a las notas.

## Licencia

El código de Achicar PDF se publica bajo licencia MIT. Ghostscript es un
componente externo con su propia licencia.
