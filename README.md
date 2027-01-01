# PC Temp Bar

Temperaturas y uso reales de CPU, gráfica y RAM, en la barra de tareas y en un widget flotante.

- **Instalar o actualizar:** descarga [PCTempBar-Setup.exe](https://github.com/AmIEviil/pc-temp-bar/releases/latest/download/PCTempBar-Setup.exe) (Windows 10 u 11 de 64 bits). Trae todo lo necesario (.NET y el driver PawnIO) y deja la app iniciando con Windows.
- **Aviso de Windows:** la app aún no está firmada. Si aparece, elige "Más información" > "Ejecutar de todas formas".
- **Desinstalar:** Configuración > Aplicaciones > PC Temp Bar. PawnIO queda, porque otros programas pueden usarlo.
- **Mover el widget:** arrástralo. Recuerda el lugar y el monitor. Se puede bloquear con clic derecho.
- **Actualizaciones:** una vez al día consulta a GitHub y avisa. Se instalan con un clic, y la búsqueda se puede apagar.
- **Configuración:** clic derecho en el widget, la tira o el ícono de la bandeja. Apariencia y espaciado con vista previa, datos visibles, permisos, actualizaciones y hasta 3 perfiles propios.
- **Detalle:** deja el mouse encima.

`--` significa que no hay lectura válida. La app nunca usa el sensor genérico de Windows, que inventa valores.

## Desarrollo

Requiere el SDK de .NET 10 o superior e Inno Setup 6.

    dotnet publish -c Release -o dist
    ISCC.exe instalador\PCTempBar.iss      (crea dist-setup\PCTempBar-Setup.exe)
    dist\PCTempBar.exe --selftest          (código de salida 0 = bien)
    dist\PCTempBar.exe --dump sensores.txt (todos los sensores; como administrador para ver la CPU)
    dist\PCTempBar.exe --no-admin          (sin pedir permisos, sin temperatura de CPU)

Para publicar una versión, cambia `<Version>` en `PCTempBar.csproj` y sube un tag igual, como `v1.1.0`. GitHub compila el instalador y deja la release como borrador; la app la ofrece recién cuando la publicas.

Los cambios llegan por pull request.

## Licencia

MIT, ver [LICENSE](LICENSE). Los componentes de terceros conservan la suya: [licencias.txt](instalador/licencias.txt). Entre ellos, la tira viene de AI Quota Bar (MIT + Commons Clause), que no permite venderla.
