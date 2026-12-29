# Croma 3.1

Ajusta el color de todas tus pantallas, prepara Windows para jugar y compara el uso de recursos entre partidas. Croma funciona en español y guarda las preferencias en tu PC.

[**Descargar para Windows x64**](https://github.com/mx34443x/Croma/releases/latest/download/Croma-Windows.zip) · [Edición Lite](https://github.com/mx34443x/Croma/releases/latest/download/Croma-Windows-Lite.zip) · [Guía de uso](Guia.txt) · [Novedades](CAMBIOS.md)

![Pantalla de rendimiento con temporizador, hardware e interruptores individuales](docs/PC.png)

## Instalar

En [Releases](https://github.com/mx34443x/Croma/releases/latest), descarga el ZIP de la versión que prefieras. Extrae todo su contenido y abre `Croma.exe`. Para buscar la app por nombre desde Inicio, ejecuta `.\Instalar.ps1` en PowerShell desde la carpeta extraída. Al actualizar, cierra la instancia anterior y vuelve a abrir Croma.

| Descarga | Cuándo elegirla |
| --- | --- |
| [**Croma-Windows.zip**](https://github.com/mx34443x/Croma/releases/latest/download/Croma-Windows.zip) | Incluye el entorno de ejecución. Recomendada para empezar. |
| [**Croma-Windows-Lite.zip**](https://github.com/mx34443x/Croma/releases/latest/download/Croma-Windows-Lite.zip) | Usa [Microsoft .NET Desktop Runtime 10 de 64 bits](https://dotnet.microsoft.com/es-es/download/dotnet/10.0) instalado en el equipo. |

Desde la versión 3.1, Croma verifica cada actualización con su clave pública. Los ejecutables se distribuyen sin certificado Authenticode. Puedes verificar cada ZIP con `Get-FileHash -Algorithm SHA256` y contrastar el resultado con [las sumas de la versión](https://github.com/mx34443x/Croma/releases/latest/download/SHA256SUMS.txt).

## Paneles de Croma

### Rendimiento

Elige **Equilibrado** para el modo Juego y la prioridad de procesos. **Rendimiento** añade los ajustes globales de NVIDIA si el controlador es compatible. Puedes desmarcar opciones individuales y elegir una sesión de 30, 60 o 120 minutos. Los cambios se revierten al detener el modo, cuando termina el tiempo o al salir. Si hubo una interrupción, usa **Restaurar PC** al volver a abrir la app.

Quitar límites de FPS o VSync puede aumentar el consumo y producir cortes en la imagen. El resultado depende del equipo y del juego.

### Color

Arrastra el separador para comparar una foto local antes y después. Hay cuatro ajustes rápidos y una mezcla favorita. La saturación admite entre 100 y 400 %, el contraste entre 70 y 140 %, el brillo entre −25 y +25 % y la temperatura entre −50 y +50. **Ctrl + Alt + C** alterna el filtro mientras juegas. El panel indica un atajo alternativo si está ocupado.

![Comparador con controles de saturación, contraste, brillo y temperatura](docs/Color.png)

El filtro afecta a todas las pantallas. El HDR y la presentación a pantalla completa pueden cambiar el resultado. Prueba el modo ventana sin bordes si el juego no muestra el efecto.

### Juegos

Cierra el juego, elige la instalación y revisa las columnas **Actual** y **Nuevo**. El perfil se mantiene después de cerrar Croma. Para volver atrás, selecciona la misma instalación y usa **Restaurar**. Croma guarda los valores que cambia y respeta las ediciones manuales posteriores al restaurar.

| Juego | Archivo | Perfiles |
| --- | --- | --- |
| Rust en Steam | `client.cfg` | Competitivo y Máximos FPS |
| Minecraft Java | `options.txt` por instancia | Competitivo y Máximos FPS |
| Anachronic | `settings.ini` de Historia u Online | Equilibrado y Máximos FPS, con la resolución y la generación de fotogramas actuales |

![Vista previa de los cambios en Minecraft Java](docs/FPS.png)

### Monitor

La gráfica cubre el último minuto. El registro recoge hasta 3600 muestras, aproximadamente una por segundo, y continúa al minimizar. El uso de CPU y RAM es global. Las lecturas de GPU, memoria de vídeo y temperatura requieren un controlador NVIDIA con NVML. Las lecturas ausentes aparecen como una raya. Para medir FPS, utiliza el contador del juego junto al monitor.

![Gráfica de CPU, GPU y RAM con lecturas de temperatura y VRAM](docs/Monitor.png)

**Para comparar dos ajustes**, registra una escena, detén la medición y exporta el CSV. Cambia una opción y repite la escena con un registro nuevo. Al detenerlo verás la media, el pico y la diferencia frente a la media anterior. Las variaciones de uso se presentan en puntos porcentuales.

![Comparación de dos sesiones con diferencias en puntos porcentuales, memoria y temperatura](docs/Resumen.png)

Las capturas usan datos de ejemplo. Las mediciones reales dependen de la carga del equipo.

### Actualizaciones

Croma 3.1 consulta [la última publicación estable](https://github.com/mx34443x/Croma/releases/latest) al abrirse y cada seis horas mientras está en uso. Descarga la edición correspondiente en segundo plano. La actualización se instala al cerrar Croma y se inicia la próxima vez que la abras. Si ya tenías Croma 3.0, instala la versión 3.1 una vez para activar esta función.

- **Buscar ahora** busca y descarga la última versión disponible. Una vez lista, puedes elegir **Cerrar y actualizar** o seguir trabajando.
- El interruptor permite desactivar las comprobaciones y descargas automáticas. Croma funciona también sin conexión.
- Croma comprueba la firma del manifiesto, el tamaño del ZIP, las huellas SHA-256 del paquete y del ejecutable, la edición, la versión y el arranque. Solo admite versiones posteriores. Conserva el ejecutable anterior con extensión `.exe.bak`.
- El programa necesita permisos de escritura en la carpeta local que contiene `Croma.exe`. Las compilaciones de desarrollo dejan el actualizador desactivado.

![Panel de la versión instalada, última consulta y preferencias de actualización](docs/Actualizaciones.png)

## Privacidad y recuperación

- Las actualizaciones hacen solicitudes HTTPS de lectura a GitHub y a su servicio de descargas. La consulta identifica la versión de Croma y se realiza sin token. No hay un servicio que permanezca activo al cerrar la aplicación.
- Croma funciona sin cuenta. Las fotos y los registros de sensores se procesan en el equipo. El CSV se escribe solo al exportar.
- Las preferencias y el estado de recuperación se guardan en `%LOCALAPPDATA%\Croma`. Conserva la subcarpeta `Perfiles` para poder restaurar las opciones de juego.
- La instalación por usuario crea un acceso directo en Inicio y guarda el ejecutable en `%LOCALAPPDATA%\Programs\Croma`. Cuando lo sustituye, conserva la versión previa con extensión `.bak`.
- El programa usa las opciones de Windows y del controlador y edita archivos de configuración compatibles. Los ejecutables de los juegos permanecen intactos.

## Compilar y probar

Croma está escrita en C# con WPF. Usa Windows x64, PowerShell y el SDK de .NET 10. Desde la raíz del proyecto ejecuta los comandos necesarios.

```powershell
# Paquete ligero y Croma.exe en la carpeta actual
.\Compilar.ps1

# Paquete completo con el entorno de ejecución
.\Compilar.ps1 -Autonomo

# Pruebas sobre datos de ejemplo y renderizado de la interfaz
dotnet run --project .\tests\Pruebas.csproj -c Release

# Pruebas de recuperación en una clave temporal del registro
dotnet run --project .\tests\Pruebas.csproj -c Release -- --pc
```

La compilación ejecuta `Croma.exe --comprobar` antes de comprimir cada edición. Esta comprobación carga la interfaz sin activar el filtro ni el modo FPS. Las pruebas opcionales `--sensores` y `--local` leen contadores del equipo y prueban perfiles sobre copias temporales de los archivos detectados. La segunda imprime los nombres de las instancias en la consola. Evita publicar esa salida si contiene información privada.

Las pruebas de integración `--desktop` y `--roundtrip` aplican cambios temporales al escritorio o al perfil del equipo. Están separadas de las pruebas habituales. Consulta la [guía](Guia.txt) antes de usarlas.

Los contadores se implementan con [GetSystemTimes de Windows](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) y las [consultas de dispositivos de NVIDIA NVML](https://docs.nvidia.com/deploy/nvml-api/latest/api/group__nvmlDeviceQueries.html).

## Publicar una actualización

Este procedimiento es para el mantenedor de **mx34443x/Croma**. Las compilaciones normales y las pruebas funcionan sin la clave de firma.

1. Cambia la versión estable `X.Y.Z` en `src/Croma.csproj`, sincroniza `src/app.manifest` y añade al principio de `CAMBIOS.md` una sección con el título `# Croma X.Y.Z`.
2. Guarda en un commit los archivos revisados de la rama `main`. El origen del repositorio debe coincidir con el proyecto de GitHub.
3. En PowerShell 7.2 o posterior, con GitHub CLI autenticada y la clave de firma de este proyecto, ejecuta `.\Publicar.ps1 -Publicar`. Sin el parámetro `-Publicar` el script solo prepara y verifica los paquetes de forma local.

El script ejecuta las pruebas, construye las dos ediciones, firma el manifiesto y valida los ZIP. Al publicar sube el commit y la etiqueta, crea la versión estable en GitHub y vuelve a comprobar el manifiesto público. Cada entrega incluye `Croma-Windows.zip`, `Croma-Windows-Lite.zip`, `Croma-update.json` y `SHA256SUMS.txt`. Los cambios de código o las etiquetas por sí solos no activan descargas.

La clave privada ECDSA P-256 se guarda en el proveedor de claves de Windows del usuario que publica. Solo su parte pública está en el repositorio. Antes de cambiar de PC o de reinstalar Windows, publica una versión de transición que confíe en la nueva clave y fírmala con la actual. Si se pierde el acceso a la clave anterior, los usuarios necesitarán instalar manualmente una versión que reconozca la sustituta.

Para ensayar una sustitución real, tras compilar ejecuta `Pruebas.exe --paquetes RUTA_AL_EXE_ANTERIOR` desde la carpeta que contiene los ZIP y el manifiesto. Usa `--canal` en lugar de `--paquetes` para comprobar los ficheros publicados. Las dos opciones ensayan la instalación en una carpeta temporal con una copia del ejecutable anterior.
