# zorrorepo
^.^

## Sintonía

Sintonía es un reproductor personal para **Windows x64** basado en GlassPlayer. Conecta una cuenta de Spotify Premium para buscar música, escuchar playlists y abrir tus canciones guardadas.

- Personaliza el tema, el color de acento y la posición de la biblioteca. Puedes elegir entre los gatitos Miga y Nori, desactivar su movimiento u ocultarlos.
- Usa el **modo de juego** para reducir sombras, desenfoques y animaciones.
- Escucha en la PC con WebView2 o envía el audio a otro dispositivo con Spotify Connect.

### Instalar y ejecutar

Necesitas **Windows 10 u 11 de 64 bits**, una cuenta de **Spotify Premium** y **Microsoft Edge WebView2 Runtime** para reproducir el audio en la PC. [Descargar WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)

1. Si tienes el paquete de Sintonía para Windows x64, extrae el ZIP completo en una carpeta. También puedes obtener `Sintonia.exe` siguiendo [Compilar desde GitHub](#compilar-desde-github).
2. Crea una app en el panel de Spotify para desarrolladores con tu cuenta Premium. Agrega exactamente `http://127.0.0.1:5543/callback` en **Redirect URIs** y, si aparecen las opciones, selecciona **Web API** y **Web Playback SDK**. [Abrir el panel de Spotify](https://developer.spotify.com/dashboard)
3. Abre `config.json`, junto a `Sintonia.exe`, y pega el **Client ID** entre las comillas de `SPOTIFY_CLIENT_ID`. Guarda el archivo. El inicio de sesión usa PKCE y solo necesita el Client ID.
4. Ejecuta `Sintonia.exe`, abre **Ajustes → Conectar** y autoriza la app en el navegador.
5. Abre **Playlists**, **Guardadas** o **Buscar**, selecciona lo que quieras escuchar y pulsa **Reproducir**.

Si actualizas a otro paquete, copia tu `config.json` a la nueva carpeta para conservar el Client ID.

### Compilar desde GitHub

Instala el SDK de .NET 8 para x64 y descarga el ZIP del código fuente de la rama `sintonia-windows`. [Descargar .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) · [Descargar código fuente ZIP](https://github.com/delgadoreyesmaximiliano-maker/zorrorepo/archive/refs/heads/sintonia-windows.zip)

Extrae el ZIP y abre PowerShell en la carpeta donde está `GlassPlayer`. Ejecuta este comando.

```powershell
dotnet publish GlassPlayer/GlassPlayer.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
```

El ejecutable y su `config.json` quedan en `artifacts/win-x64/`. Abre esa carpeta y sigue los pasos de instalación.

### Apariencia y modo de juego

- En **Ajustes → Apariencia** puedes cambiar el tema, elegir el acento o mover la biblioteca. Prueba **Sakura** y **Matcha** para usar tonos pastel. Pulsa al gatito junto a la portada para acariciarlo.
- En **Ajustes → Rendimiento**, activa **Modo de juego** para reducir los efectos visuales. Al minimizar Sintonía, el audio sigue sonando y se suspenden las actualizaciones del progreso.
- Si quieres escuchar en tu teléfono o altavoz, abre Spotify en ese dispositivo. En **Ajustes → Salida de audio**, pulsa **Actualizar**, elige el dispositivo y confirma con **Usar esta salida**. Spotify Connect reproduce el audio allí y Sintonía libera WebView2 en la PC.

Spotify puede limitar el acceso al contenido de playlists que no te pertenecen. Selecciona la playlist y pulsa **Reproducir** para enviar la lista completa a Spotify.

### Código y licencia

El código de Sintonía está en la rama `sintonia-windows`. El pull request #1 reúne los cambios de la app. [Ver código fuente](https://github.com/delgadoreyesmaximiliano-maker/zorrorepo/tree/sintonia-windows) · [Ver pull request #1](https://github.com/delgadoreyesmaximiliano-maker/zorrorepo/pull/1)

Sintonía adapta GlassPlayer de Jonzu00 y se distribuye bajo la licencia GPL v3. Spotify y sus marcas pertenecen a Spotify. [GlassPlayer](https://github.com/Jonzu00/GlassPlayer/tree/600c7efb378edb4fc08c6b35486f951ec71c2e62) · [Licencia GPL v3](https://github.com/delgadoreyesmaximiliano-maker/zorrorepo/blob/sintonia-windows/LICENSE)
