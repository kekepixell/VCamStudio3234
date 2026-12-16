# VCam Studio 0.2 — cámara virtual para Windows 11

Cámara virtual real (Media Foundation Virtual Camera) con editor de fotos y vídeos.
Aparece como **«VCam Studio»** en Chrome, Edge, Zoom, Discord, Teams, OBS…

## Qué incluye
- Biblioteca de fotos y vídeos (arrastrar y soltar, ordenar, quitar). Cambiar de elemento no interrumpe la cámara.
- Encuadre: zoom, mover (arrastrando en la vista previa), rotación libre y de 90°, espejo, voltear, ajustar/rellenar/estirar.
- Recorte por los cuatro lados. Brillo y contraste.
- Vídeo: reproducir, pausar, buscar, repetir. Lista: pase automático de fotos y repetición de lista.
- Salida: resoluciones 16:9, 4:3, 1:1 y vertical; 15/24/30/60 fps; calidad de escalado; cambio de orientación.
- Vista previa = el mismo fotograma que recibe la cámara.

## Arquitectura
```
VCamStudio.exe (C#/WPF)  --memoria compartida "Global\VCamStudioFrame"-->  VCamSource.dll (C++/COM, en Frame Server)
        |                                                                          |
        +-- VCamHelper.exe (crea la cámara virtual con MFCreateVirtualCamera)      +--> Chrome / Zoom / Discord ...
```
- `src/source`   — DLL de la fuente de vídeo (IMFMediaSource). Lee la memoria compartida, convierte BGRA→NV12 y escala.
- `src/helper`   — VCamHelper.exe: registro COM y cámara virtual.
- `app/`         — VCamStudio.exe (interfaz, edición, vídeo, composición).
- `installer/`   — instalador Inno Setup.

## Compilación (GitHub Actions)
Cada subida al repositorio compila todo en un Windows real. En la pestaña **Actions** de la última ejecución:
- `VCamStudio-Instalador` → `VCamStudio-Setup.exe` (recomendado)
- `VCamStudio-Portable` → carpeta con todos los archivos

## Requisitos y límites conocidos
- Windows 11 (compilación 22000 o superior), 64 bits. La aplicación pide permisos de administrador al abrirse.
- Los formatos de vídeo dependen de los códecs de Windows: MP4 (H.264) es lo más seguro; HEVC, AVIF o HEIC pueden requerir extensiones de Microsoft Store.
- Los GIF animados se usan como imagen fija. El vídeo se emite sin sonido.
- Algunas aplicaciones antiguas solo basadas en DirectShow pueden no listar cámaras virtuales de Media Foundation.
- Registro de diagnóstico: `C:\ProgramData\VCamStudio\` (`app.log` y `vcam.log`).
