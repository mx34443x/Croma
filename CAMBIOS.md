# Croma 3.1.0

## Actualizaciones desde GitHub

- Croma comprueba las versiones estables al arrancar y cada seis horas. Descarga en segundo plano la edición que tienes instalada y aplica el cambio al cerrar.
- En **Actualizaciones** puedes buscar una versión a mano, consultar la última comprobación o desactivar las descargas automáticas.
- Se verifica la firma del manifiesto, el tamaño, los hashes SHA-256 del ZIP y del ejecutable, la edición y el arranque. Croma conserva una copia del ejecutable anterior junto a la aplicación.
- Los ajustes de color, los perfiles y las copias de recuperación siguen en la carpeta de datos de cada usuario.

## Instalación

Si utilizas Croma 3.0 o anterior, descarga esta versión una vez. Extrae **Croma-Windows.zip** para Windows x64, o **Croma-Windows-Lite.zip** si tienes .NET Desktop Runtime 10 x64. Abre Croma.exe o ejecuta **Instalar.ps1** para añadirla a Inicio.

Las futuras actualizaciones estables llegan automáticamente desde esta versión. **Croma-update.json** y **SHA256SUMS.txt** son archivos de verificación. La firma de actualización de Croma es independiente de Authenticode. Los ejecutables no llevan certificado comercial de Windows.

# Croma 3.0.0

## Novedades

- Nuevo diseño con navegación lateral y cuatro paneles. El inicio muestra el hardware, la resolución, la frecuencia y el estado de los modos activos.
- **Color** combina saturación, contraste, brillo y temperatura. Permite comparar una foto del equipo, guardar una mezcla favorita y conservar la intensidad elegida en Croma 2.0.
- **Rendimiento** añade los ajustes rápidos Equilibrado y Rendimiento, además de un temporizador de 30, 60 o 120 minutos.
- **Juegos** incorpora perfiles independientes para Anachronic Historia y Online. Conserva los ajustes de resolución y generación de fotogramas. Siguen disponibles Rust y Minecraft Java.
- **Monitor** muestra las curvas de CPU, GPU y RAM, las lecturas compatibles de temperatura y VRAM, y el resumen de cada registro con medias y picos. Compara dos registros consecutivos y exporta los datos en CSV.
- El instalador conserva una copia del ejecutable anterior. El modo de comprobación verifica la carga de recursos antes de crear cada ZIP.

## Descargas

Extrae **Croma-Windows.zip** para usar la edición completa en Windows x64. La edición **Croma-Windows-Lite.zip** requiere .NET Desktop Runtime 10 x64. Si ya tenías Croma abierta, ciérrala y vuelve a abrirla después de actualizar.

Las dos ediciones se distribuyen sin firma digital. Los valores SHA-256 de los ZIP están en **SHA256SUMS.txt**.
