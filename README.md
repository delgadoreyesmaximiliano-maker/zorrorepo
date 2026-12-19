# zorrorepo
^.^

## Sintonía para Windows

Reproductor personal basado en GlassPlayer. Conecta una cuenta de Spotify Premium, consulta tus playlists y canciones guardadas, y busca canciones o artistas. Sintonía usa el SDK oficial de Spotify dentro de Microsoft Edge WebView2.

### Ejecutar

1. Extrae el paquete para Windows x64 y abre la carpeta que contiene `Sintonia.exe`. Instala [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) si tu equipo aún no lo tiene.
2. Con tu cuenta Premium, crea una aplicación en el [Spotify Developer Dashboard](https://developer.spotify.com/dashboard). Registra exactamente `http://127.0.0.1:5543/callback` en **Redirect URIs**. Selecciona **Web API** y **Web Playback SDK** si el panel solicita las interfaces.
3. Abre `config.json` con el Bloc de notas y pega el Client ID entre las comillas de `SPOTIFY_CLIENT_ID`. Guarda el archivo. Sintonía usa el flujo PKCE y solo pide el Client ID.
4. Abre `Sintonia.exe`. En **Ajustes** pulsa **Conectar** y completa el inicio de sesión en la página de Spotify.
5. Usa **Playlists**, **Guardadas** o **Buscar**. Selecciona un elemento y pulsa **Reproducir**. También puedes abrir una playlist o reproducir una canción con doble clic o Intro, según el elemento.

Spotify puede limitar el acceso a los elementos de playlists que no te pertenecen. La opción **Reproducir** envía la playlist completa directamente a Spotify. Si la reproducción integrada falla, puedes habilitar la alternativa en **Ajustes** y activar primero Spotify de escritorio reproduciendo una canción allí.

### Personalizar la interfaz

Abre **Ajustes → Apariencia** para elegir un tema, un color de acento o el lado de la biblioteca. Puedes usar las muestras de color, escribir un valor como `#B4A5FF` o dejar que el tema elija el color. La app guarda estas preferencias al cambiarlas. **Restablecer** recupera la apariencia original.

Prueba **Sakura** o **Matcha** para una paleta pastel. En **Gatito** puedes elegir a Miga o Nori y acariciarlos con un clic junto a la portada. También puedes ocultar al gatito o mantenerlo quieto con **Animar al gatito**.

### Jugar mientras escuchas música

- Activa **Ajustes → Rendimiento → Modo de juego** para quitar el acrílico, las sombras y el fondo difuminado, pausar las animaciones del gatito y espaciar la actualización de los controles. Al minimizar Sintonía, se suspenden las actualizaciones de progreso. El audio sigue reproduciéndose.
- Para que el teléfono o altavoz se encargue del audio, abre Spotify allí y ve a **Ajustes → Salida de audio → Actualizar**. Elige ese dispositivo y pulsa **Usar esta salida**. Sintonía lo controla con Spotify Connect y libera su reproductor WebView2 cuando cambia a otra salida.
- **Esta PC (integrado)** reproduce en tus auriculares o altavoces de Windows mediante el SDK de Spotify y WebView2. Puedes combinar esa salida con el modo de juego.

### Compilar

Con el SDK de .NET 8, ejecuta este comando desde la raíz del repo.

```powershell
dotnet publish GlassPlayer/GlassPlayer.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
```

### Licencia

Sintonía adapta [GlassPlayer de Jonzu00](https://github.com/Jonzu00/GlassPlayer/tree/600c7efb378edb4fc08c6b35486f951ec71c2e62). Las modificaciones se distribuyen bajo [GPL v3](LICENSE). El [código fuente de Sintonía](https://github.com/delgadoreyesmaximiliano-maker/zorrorepo/tree/sintonia-windows) está disponible en este repositorio. Spotify y sus marcas pertenecen a Spotify.
