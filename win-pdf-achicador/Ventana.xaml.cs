using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

public partial class Ventana : Window
{
    const string GhostscriptApi = "https://api.github.com/repos/ArtifexSoftware/ghostpdl-downloads/releases/latest";
    const string GhostscriptPage = "https://ghostscript.com/releases/gsdnld.html";
    const string Flecha = "", Tilde = "";
    static readonly string SettingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Achicar PDF", "tamano-maximo.txt");

    readonly string[] startupFiles;
    string? gs;
    Compressor? active;
    string? salida; // el último PDF achicado, para «mostrar ahora»
    TaskCompletionSource<bool>? respuesta; // hay una pregunta en la tarjeta, esperando
    FrameworkElement? abajo; // lo que muestra la zona de abajo de la tarjeta
    bool working, updateOffered, buscando, anticipando, conBorrar, borrando, encima, dentro, espera;
    string? nuevoExe; // descargado y verificado: reemplaza al actual al reiniciar

    public Ventana(string[] files)
    {
        startupFiles = files;
        InitializeComponent();
        Reposo();
        try { target.Text = File.ReadAllText(SettingsFile).Trim(); } catch { } // la primera vez no hay tamaño guardado
        UpdateModeUi();

        actualizar.Click += async (_, _) =>
        {
            if (nuevoExe is null) await BuscarActualizacion(manual: true);
            else Reiniciar();
        };
        target.TextChanged += (_, _) => UpdateModeUi();
        // Solo megas enteros: nadie necesita 2,5 MB, y así el campo chico alcanza.
        target.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        borrar.Click += (_, _) => Borrar();
        // La cruz gira un cuarto de vuelta antes de borrar: dice qué va a hacer.
        borrar.MouseEnter += (_, _) => Resorte.Animar((borrar, "giro"), 90, v => borrarGiro.Angle = v, rigidez: 380, rebote: 0.3, reposo: 0);
        borrar.MouseLeave += (_, _) => Resorte.Animar((borrar, "giro"), 0, v => borrarGiro.Angle = v, rigidez: 380, rebote: 0.3);
        emailPreset.Click += (_, _) => Elegir(10);
        portalPreset.Click += (_, _) => Elegir(2);
        mostrar.Click += (_, _) => OpenOutput();
        cancelar.Click += (_, _) =>
        {
            cancelar.IsEnabled = false;
            // Fuera del hilo de la ventana: esperar a que Ghostscript suelte sus archivos la dejaba congelada.
            if (active is { } c) Task.Run(c.Cancel);
        };
        aceptar.Click += (_, _) => Contestar(true);
        rechazar.Click += (_, _) => Contestar(false);
        foreach (var b in new[] { emailPreset, portalPreset, cancelar, mostrar, aceptar, rechazar }) Vivo(b);

        // El modo manual se prende tocándolo, en una opción o al lado. Con Checked además del clic, porque un lector de
        // pantalla elige sin hacer clic.
        manual.MouseLeftButtonUp += (_, _) => PrenderManual();
        manual.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => PrenderManual()));
        manual.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => PrenderManual()));
        // Quien toca un «Quitar color» que estaba marcado y en espera lo quiere usar: no se desmarca.
        gray.Unchecked += (_, _) => { if (espera) gray.IsChecked = true; };
        manual.MouseEnter += (_, _) => Atenuar();
        manual.MouseLeave += (_, _) => Atenuar();
        // Al abrir, y cuando Windows pasa de claro a oscuro: WPF no avisa, pero a la ventana le cambia el color de letra.
        SourceInitialized += (_, _) =>
        {
            Tema();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(SinDestello);
        };
        DependencyPropertyDescriptor.FromProperty(ForegroundProperty, typeof(Window)).AddValueChanged(this, (_, _) => Tema());

        // Los botones de adentro de la tarjeta también avisan su clic a la tarjeta: solo cuenta el de ella.
        tarjeta.Click += async (_, e) =>
        {
            if (e.OriginalSource == tarjeta && respuesta is null) await PickAndCompress();
        };
        // Lo que va a pasar se insinúa: la tarjeta cede bajo el puntero antes de abrir el diálogo.
        tarjeta.PreviewMouseLeftButtonDown += (_, e) => { if (!EnBoton(e) && respuesta is null) Escalar(0.985); };
        tarjeta.PreviewMouseLeftButtonUp += (_, _) => Levantar();
        // Todo lo que se puede tocar responde: al pasar por encima la tarjeta se levanta y su sombra crece.
        tarjeta.MouseEnter += (_, _) => { encima = true; Levantar(); };
        tarjeta.MouseLeave += (_, _) => { encima = false; Levantar(); };
        Levantar(); // desde el arranque, la escala y la sombra son las del reposo: si no, saltan al pasar por primera vez
        // Al soltar un PDF en el centro, el puntero queda justo sobre el nombre: la ruta sale solo si hace falta.
        titulo.ToolTipOpening += (_, e) =>
        {
            e.Handled = !Cortado(titulo);
            ToolTipService.SetVerticalOffset(titulo, titulo.ActualHeight);
        };
        actualizar.MouseEnter += (_, _) => Pulsar(actualizar, actualizarEscala, 1.08);
        actualizar.MouseLeave += (_, _) => Pulsar(actualizar, actualizarEscala, 1);
        actualizar.PreviewMouseLeftButtonDown += (_, _) => Pulsar(actualizar, actualizarEscala, 0.92);
        actualizar.PreviewMouseLeftButtonUp += (_, _) => Pulsar(actualizar, actualizarEscala, actualizar.IsMouseOver ? 1.08 : 1);
        borrar.PreviewMouseLeftButtonDown += (_, _) => Pulsar(borrar, borrarEscala, 0.8);
        DragEnter += (_, e) => Arrastre(e);
        DragOver += (_, e) => Arrastre(e);
        // WPF avisa DragLeave también al pasar de un elemento a otro adentro, y en la misma llamada DragEnter. Por eso
        // se espera a que termine: si nadie volvió a entrar, salió de la ventana.
        // ponytail-keep: la posición no sirve para saberlo. Al salir, WPF manda la esquina del último elemento: si el
        // PDF salía rápido desde la tarjeta parecía seguir adentro, y la prensa se quedaba levantada esperándolo.
        DragLeave += (_, _) =>
        {
            dentro = false;
            Dispatcher.BeginInvoke(() => { if (!dentro) Anticipar(false); });
        };
        Drop += (_, e) =>
        {
            Anticipar(false);
            if (gs is null || working || e.Data.GetData(DataFormats.FileDrop) is not string[] dropped) return;
            Apretar();
            _ = CompressAll(dropped);
        };
        // Sin esto Ghostscript seguiría corriendo solo y dejaría sus temporales.
        Closing += (_, _) =>
        {
            active?.Cancel();
            active?.Dispose();
        };
        ContentRendered += async (_, _) =>
        {
            // La prensa se luce una vez al abrir: la ventana llega con la platina a fondo, y acá suelta.
            Prensa(0, desde: 1, rebote: 0.35);
            AddToSendTo();
            actualizar.ToolTip = $"Versión {Actualizador.Actual} · buscar actualización";
            _ = BuscarActualizacion(manual: false);
            // La versión anterior se cierra apenas abre esta: un rato después ya se puede borrar.
            Luego(3000, Actualizador.BorrarViejo);
            if (await EnsureGhostscript() && startupFiles.Length > 0) await CompressAll(startupFiles);
        };
    }

    int ManualPpi => int.Parse((string)new[] { light, normal, quality }.First(r => r.IsChecked == true).Tag);

    // Un botón de adentro de la tarjeta, o la barra para bajar por la lista.
    static bool EnBoton(MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase or Thumb) return d is not Button { Name: "tarjeta" };
        return false;
    }

    async Task PickAndCompress()
    {
        if (working || !await EnsureGhostscript()) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Elige los PDF para achicar",
            Filter = "PDF (*.pdf)|*.pdf|Todos los archivos (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true)
        {
            Apretar();
            await CompressAll(dialog.FileNames);
        }
    }

    async Task CompressAll(string[] paths)
    {
        if (working || gs is null) return;
        // Una carpeta cuenta como todos los PDF que tiene adentro.
        var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.pdf") : [p])
            .Where(p => p.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (files.Length == 0)
        {
            Problema("Eso no es un PDF");
            return;
        }
        if (!Compressor.TryParseMegabytes(target.Text, out var maxBytes))
        {
            Problema("Tamaño inválido");
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile, target.Text.Trim());
        }
        catch { } // recordar el tamaño es un extra

        working = true;
        // Soltar un PDF con la pregunta del Ghostscript viejo a la vista es dejarla pasar. No se contesta «ahora no»: la
        // respuesta llega un momento después y, si el PDF ya pesaba menos, volvía a poner «Tira tus PDF aquí» encima.
        respuesta = null;
        var results = new List<(string file, Hecho hecho)>();
        try
        {
            foreach (var file in files)
            {
                // Al cancelar, los que faltaban también se cuentan como cancelados.
                var hecho = results.LastOrDefault().hecho is { Cancelled: true } cancelado
                    ? cancelado
                    : await CompressOne(file, maxBytes, files.Length > 1 ? $"{results.Count + 1} de {files.Length}: " : "");
                results.Add((file, hecho));
            }
        }
        finally
        {
            working = false;
        }

        var listos = results.Where(r => r.hecho.Output is not null).ToList();
        // Se cuentan todos los que quedaron igual: primero los que fallaron, después los que no hacía falta tocar.
        var iguales = results.Where(r => r.hecho.Output is null).OrderBy(r => r.hecho.Leve).ToList();
        var fallo = iguales.Any(r => !r.hecho.Leve);
        if (files.Length > 1)
        {
            Decir($"{files.Length} PDF", $"{listos.Count} de {files.Length} achicados", rojo: listos.Count > 0 || fallo, resultado: true,
                iguales.Select(r => Fila(Path.GetFileName(r.file), r.hecho.Corto, r.hecho.Message)));
        }
        else if (results[0].hecho is { Output: not null } h)
        {
            Decir(Path.GetFileName(files[0]), Ahorro(h.Original, h.Original), rojo: true, resultado: true, h.Notas.Select(Nota));
            // El tamaño nuevo rueda desde el original hasta donde quedó.
            Resorte.Animar((bajada, "tamaño"), h.Final, v => bajada.Text = Ahorro(h.Original, (long)v), desde: h.Original, rigidez: 60);
        }
        else
        {
            Decir(Path.GetFileName(files[0]), results[0].hecho.Message, rojo: fallo);
        }
        titulo.ToolTip = files.Length == 1 ? files[0] : null;

        if (listos.Count > 0)
        {
            salida = listos[^1].hecho.Output;
            Zona(mostrar);
            // Un último apretón, a fondo. Ahí la prensa suelta con un rebote, el fajo queda finito y el PDF sale.
            Prensa(1, rigidez: 1600, alLlegar: () =>
            {
                fajo = FajoFino;
                Prensa(0, rebote: 0.4);
                Volar();
            });
        }
        else
        {
            Reposo(conBajada: true);
            if (fallo) Sacudir();
        }
    }

    // Corto es la razón para la lista, cuando son varios. Leve es lo que quedó igual sin que nada fallara (ya pesaba menos,
    // lo canceló, no quiso tocar uno firmado): va sin rojo y sin sacudida, que son para los errores.
    sealed record Hecho(string? Output, string Message, string Corto = "", bool Leve = false, bool Cancelled = false, long Original = 0, long Final = 0)
    {
        public List<string> Notas { get; } = [];
    }

    async Task<Hecho> CompressOne(string input, long? maxBytes, string label)
    {
        var finished = false; // los avisos de progreso llegan en diferido y no deben pisar el resultado
        using var compressor = new Compressor(gs!, new Progress<(string Text, int Percent)>(p =>
        {
            if (finished) return;
            estado.Text = p.Text;
            Progreso(p.Percent);
        }));
        active = compressor;
        try
        {
            var original = new FileInfo(input).Length;
            var nombre = $"{label}{Path.GetFileName(input)}";
            static string Original(long v) => $"original: {FormatSize(v)}";
            Decir(nombre, Original(original));
            titulo.ToolTip = input;
            // Una cifra importante sube desde cero; al terminar, la misma sigue rodando hasta el resultado.
            Resorte.Animar((bajada, "tamaño"), original, v => bajada.Text = Original((long)v), desde: 0, rigidez: 120);
            if (original <= maxBytes) return new(null, "Ya pesa menos de lo que necesitas", "ya pesa menos", Leve: true);
            estado.Text = "";
            Trabajo(cancelable: true);
            Progreso(0);
            if (Compressor.HasSignature(input))
            {
                if (!await Preguntar(nombre, "Tiene firma digital. Si lo achicas, la firma deja de ser válida.", "achicarlo igual", "no tocarlo"))
                    return new(null, "No lo toqué porque tiene firma digital", "tiene firma digital", Leve: true);
                Decir(nombre, Original(original));
                Trabajo(cancelable: true);
            }

            var best = maxBytes is long max
                ? await compressor.ToTarget(input, max)
                : await compressor.Manual(input, ManualPpi, gray.IsChecked == true);
            if (best is null) return new(null, $"No entra ni a {Compressor.MinPpi} PPI en gris: sube el tamaño máximo", "no entra ni en gris");
            if (best.Size >= original) return new(null, "Ya estaba bien comprimido: no lo toqué", "ya estaba comprimido", Leve: true);

            var hecho = new Hecho(Save(best, input), "", Original: original, Final: best.Size);
            if (maxBytes is not null && best.Gray) hecho.Notas.Add("en gris");
            if (best.Ppi < 75) hecho.Notas.Add("calidad baja: si puedes, sube el tamaño");
            return hecho;
        }
        catch (OperationCanceledException)
        {
            return new(null, "cancelado", "cancelado", Leve: true, Cancelled: true);
        }
        catch (Exception ex)
        {
            return new(null, ex.Message, (ex as CompressException)?.Corto ?? "no se pudo achicar");
        }
        finally
        {
            finished = true;
            active = null;
        }
    }

    static string Ahorro(long original, long size) =>
        $"{FormatSize(original)} → {FormatSize(size)} (-{100 - size * 100 / original}%)";

    // Junto al original; si esa carpeta no deja escribir (adjuntos, red), en Documentos.
    static string Save(Attempt best, string input)
    {
        var name = $"{Path.GetFileNameWithoutExtension(input)} {(best.Ppi is int ppi ? $"ppi{ppi}" : "optimizado")} {(best.Gray ? "Gris" : "Color")}.pdf";
        var output = Path.Combine(Path.GetDirectoryName(input)!, name);
        try
        {
            File.Move(best.Path, output, true);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
            File.Move(best.Path, output, true);
        }
        return output;
    }

    void OpenOutput()
    {
        if (salida is not null && File.Exists(salida))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{salida}\"") { UseShellExecute = true });
    }

    // ---- Los colores ----

    // Lo que hay que retocarle al tema de Windows, en claro y en oscuro.
    void Tema()
    {
        // Todavía no están: al arrancar llegan un momento después.
        if (Application.Current.TryFindResource("TextFillColorSecondaryBrush") is not SolidColorBrush { Color: var c } ||
            Application.Current.TryFindResource("SolidBackgroundFillColorBaseBrush") is not SolidColorBrush { Color: var fondo }) return;

        // WPF oscurece la barra del título solo en Windows 11: en el 10 quedaba blanca arriba de la ventana oscura.
        var oscuro = c.R > 127 ? 1 : 0;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref oscuro, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE

        // El gris de los textos es negro, o blanco, a medio transparentar, y WPF dibuja más claras de la cuenta las letras
        // así: en modo claro tenía que dar 6:1 y en la pantalla daba 3,2. El mismo gris, pero opaco, sale como es.
        byte Opaco(byte arriba, byte abajo) => (byte)((arriba * c.A + abajo * (255 - c.A)) / 255);
        var gris = Color.FromRgb(Opaco(c.R, fondo.R), Opaco(c.G, fondo.G), Opaco(c.B, fondo.B));
        Resources["TextFillColorSecondaryBrush"] = new SolidColorBrush(gris);
        Atenuar();
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr ventana, int atributo, ref int valor, int largo);

    // Windows muestra la ventana antes del primer dibujo de WPF, y hasta ahí se la veía blanca: en modo oscuro, un
    // destello la primera vez que se abre. Se la pinta del color que va a tener en el primer aviso que llega con la ventana
    // a la vista, y una sola vez: después taparía lo que ya dibujó WPF.
    // ponytail-keep: con el pincel de la clase seguía blanca, porque WPF contesta que del fondo se ocupa él y no pinta
    // nada. En WM_NCPAINT llegaba tarde: Windows antes la activa, y eran más de 20 ms en blanco. Y tapada con DWMWA_CLOAK
    // hasta el primer dibujo, en Windows 11 no volvía a aparecer.
    IntPtr SinDestello(IntPtr ventana, int aviso, IntPtr w, IntPtr l, ref bool hecho)
    {
        if (!IsWindowVisible(ventana)) return 0;
        HwndSource.FromHwnd(ventana).RemoveHook(SinDestello);
        // En Windows 11 el fondo es transparente, y el negro pintado así también: se ve el Mica.
        var fondo = Background is SolidColorBrush { Color: { A: 255 } c } ? c.R | c.G << 8 | c.B << 16 : 0;
        var lienzo = GetDC(ventana);
        _ = SetBkColor(lienzo, fondo);
        ExtTextOut(lienzo, 0, 0, 2, [0, 0, 32767, 32767], null, 0, 0); // 2 = ETO_OPAQUE: sin texto, pinta el rectángulo
        _ = ReleaseDC(ventana, lienzo);
        return 0;
    }

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr ventana);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr ventana);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr ventana, IntPtr lienzo);

    [DllImport("gdi32.dll")]
    static extern int SetBkColor(IntPtr lienzo, int color);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    static extern bool ExtTextOut(IntPtr lienzo, int x, int y, int opciones, int[] zona, string? texto, int largo, IntPtr espacios);

    // ---- Los modos ----

    void UpdateModeUi()
    {
        var smart = target.Text.Trim().Length > 0 && target.Text.Trim() != "0";
        // Con un tamaño escrito manda el modo inteligente, y el manual espera.
        espera = smart;
        Atenuar();
        manual.Cursor = smart ? Cursors.Hand : null;
        manual.ToolTip = smart ? "Haz clic para usar el modo manual" : null;
        targetLabel.SetResourceReference(TextBlock.ForegroundProperty, smart ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
        megabytes.SetResourceReference(TextBlock.ForegroundProperty, smart ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");

        // La cruz crece desde el centro cuando hay algo para borrar, y se achica cuando no.
        var hay = target.Text.Length > 0;
        if (hay == conBorrar || borrando) return;
        conBorrar = hay;
        borrar.IsHitTestVisible = hay;
        Resorte.Animar((borrar, "escala"), hay ? 1 : 0.4, v => borrarEscala.ScaleX = borrarEscala.ScaleY = v, rigidez: 420, rebote: hay ? 0.4 : 0);
        Opacidad(borrar, hay ? 1 : 0);
    }

    // En espera se atenúa y pierde el azul, que lo hacía parecer prendido, pero se tiene que poder leer: con el gris que usa
    // Windows para lo deshabilitado daba 1,9:1 en modo claro, y así da 5. Al pasar por encima se aclara: avisa que se toca.
    void Atenuar()
    {
        Opacidad(manual, !espera ? 1 : manual.IsMouseOver ? 0.85 : 0.7);
        foreach (var clave in new[] { "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke",
                     "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundStrokeChecked" })
        {
            if (espera && TryFindResource("TextFillColorSecondaryBrush") is { } gris) manual.Resources[clave] = gris;
            else manual.Resources.Remove(clave);
        }
    }

    // El tamaño se va a su cruz, igual que si la hubieran tocado, y el modo manual queda con lo que se eligió.
    void PrenderManual()
    {
        if (espera) Borrar(enfocar: false);
    }

    // Los atajos no saltan al número: lo hacen rodar desde el que había.
    void Elegir(int mb)
    {
        int.TryParse(target.Text, out var desde);
        Resorte.Animar((target, "mb"), mb, v => target.Text = Math.Round(v).ToString(), desde: desde, rigidez: 160);
    }

    // ---- La tarjeta ----

    // Sin trabajo: la invitación a soltar PDF, centrada.
    void Reposo(bool conBajada = false)
    {
        if (!conBajada)
        {
            Decir("Tira tus PDF aquí", "o haz clic para buscar");
            titulo.ToolTip = null;
        }
        Zona(null);
        if (IsLoaded) Prensa(0, rebote: 0.4); // antes de mostrarse, no: la primera vez suelta en ContentRendered
    }

    void Trabajo(bool cancelable)
    {
        cancelar.IsEnabled = true;
        cancelar.Visibility = cancelable ? Visibility.Visible : Visibility.Collapsed;
        estado.Margin = new(0, 0, cancelable ? 96 : 0, 0);
        Zona(trabajo);
    }

    // Pregunta adentro de la tarjeta y espera la respuesta. Antes salía un cartel de Windows encima, que tapaba la prensa.
    Task<bool> Preguntar(string que, string texto, string si, string? no, bool error = false)
    {
        respuesta = new();
        Decir(que, texto, rojo: error);
        aceptar.Content = si;
        rechazar.Content = no;
        rechazar.Visibility = no is null ? Visibility.Collapsed : Visibility.Visible;
        rechazar.IsCancel = !error; // Esc dice que no. En un error, el segundo botón abre una página: no es un «no».
        AutomationProperties.SetHelpText(aceptar, $"{que}. {texto}"); // el lector de pantalla lee lo que tiene el foco
        Zona(pregunta);
        aceptar.Focus();
        // Si está en otra ventana, el botón de la barra de tareas titila, como hacía el cartel.
        if (!IsActive) Activate();
        return respuesta.Task;
    }

    void Contestar(bool v)
    {
        var r = respuesta;
        respuesta = null; // antes de avisar: lo que sigue puede ser otra pregunta
        r?.SetResult(v);
    }

    // La zona de abajo muestra una sola cosa. Lo que llega entra subiendo; lo que se va se funde rápido, así no se leen los
    // dos juntos, y el contenido sube o baja para hacerle lugar.
    void Zona(FrameworkElement? que)
    {
        // Mientras pregunta, la tarjeta deja de ser un botón: se contesta con los de adentro.
        tarjeta.Focusable = que != pregunta;
        tarjeta.Cursor = que == pregunta ? Cursors.Arrow : Cursors.Hand;
        Levantar();

        foreach (var el in new FrameworkElement[] { trabajo, mostrar, pregunta })
        {
            if (el == que)
            {
                // Se compara con lo que hay, y no con si se ve: con dos PDF firmados seguidos, la segunda pregunta llegaba
                // cuando la primera recién empezaba a irse, y se iba con ella.
                if (el == abajo) continue;
                el.Visibility = Visibility.Visible;
                var corrida = el == mostrar ? mostrarCorrida : el.RenderTransform as TranslateTransform ?? (TranslateTransform)(el.RenderTransform = new TranslateTransform());
                if (el == mostrar && abajo == trabajo && !Resorte.Quieto) DeLaBarra();
                else Aparecer(el, corrida, desdeY: 12);
            }
            else if (el.Visibility == Visibility.Visible)
            {
                var ese = el;
                // Sin animaciones, en el acto: fundiéndose los dos a la vez, el botón se leía encima del porcentaje.
                if (Resorte.Quieto) ese.Visibility = Visibility.Collapsed;
                else Opacidad(ese, 0, alTerminar: () => { if (ese.Opacity < 0.01) ese.Visibility = Visibility.Collapsed; }, rigidez: 3600); // con 900 se leían encimados «no tocarlo» y «cancelar»
            }
        }
        abajo = que;
        var y = que is null ? (zona.Height + zona.Margin.Top) / 2 : 0;
        Resorte.Animar((contenido, "y"), y, v => contenidoCorrida.Y = v, rigidez: 240, rebote: 0.12);
    }

    // La barra se convierte en el botón: arranca siendo el azul de la barra, viaja al centro y crece. Cambia el tamaño de
    // verdad, porque con una escala se deformarían las esquinas.
    // ponytail-keep: viaja el botón mismo. Con una copia azul que viajaba y el botón apareciendo en su lugar, por un
    // momento se veían dos botones corridos.
    void DeLaBarra()
    {
        // Con el tipo con que se guardaron: con (Button, string) la clave es otra y no olvida nada.
        Resorte.Olvidar(((UIElement)mostrar, "opacidad"));
        Resorte.Olvidar(((FrameworkElement)mostrar, "y"));
        mostrar.Opacity = 1;
        mostrar.Width = mostrar.Height = double.NaN;
        zona.UpdateLayout(); // recién se hizo visible: sin esto todavía mide cero
        var a = mostrar.RenderSize;
        var de = progreso.TransformToAncestor(zona).TransformBounds(new Rect(1, 1, Math.Max(0, progreso.ActualWidth - 2) * progreso.Value / 100, 2));
        var (dx, dy) = (de.X + de.Width / 2 - zona.ActualWidth / 2, de.Y + de.Height / 2 - zona.ActualHeight / 2);
        Resorte.Olvidar((progreso, "valor"));
        progreso.Value = 0; // el azul ya no está en la barra: es el botón
        Resorte.Animar((mostrar, "barra"), 1, t =>
        {
            mostrar.Width = Math.Max(0, de.Width + (a.Width - de.Width) * t);
            mostrar.Height = Math.Max(0, de.Height + (a.Height - de.Height) * t);
            mostrarCorrida.X = dx * (1 - t);
            mostrarCorrida.Y = dy * (1 - t);
            mostrarTexto.Opacity = Math.Clamp((t - 0.8) / 0.2, 0, 1); // antes todavía no entra, y se veía cortado por abajo
        }, desde: 0, rigidez: 220, rebote: 0.15, alLlegar: () => mostrar.Width = mostrar.Height = double.NaN);
    }

    // Los dos renglones de la tarjeta, y lo que haya para contar abajo. Manda el de arriba. Cuando hay un resultado manda él:
    // el nombre se achica y el número crece en su lugar.
    void Decir(string arriba, string abajo, bool rojo = false, bool resultado = false, IEnumerable<UIElement>? detalles = null)
    {
        titulo.SetResourceReference(TextBlock.ForegroundProperty, resultado ? "TextFillColorSecondaryBrush" : "TextFillColorPrimaryBrush");
        Rojo(rojo);
        bajada.FontWeight = resultado ? FontWeights.SemiBold : FontWeights.Normal;
        Poner(titulo, arriba, resultado ? 13 : 18);
        Poner(bajada, abajo, resultado ? 20 : 13, entra: !resultado);
        Detalle(detalles ?? []);
    }

    void Detalle(IEnumerable<UIElement> que)
    {
        var nuevas = que.ToList();
        var hay = nuevas.Count > 0;
        if (hay)
        {
            filas.Children.Clear();
            foreach (var f in nuevas) filas.Children.Add(f);
            filas.Margin = new(0, 4, nuevas.Count > 3 ? 14 : 0, 0); // la barra para bajar pisaba las razones
            detalle.ScrollToTop();
        }
        detalle.Focusable = nuevas.Count > 3; // para bajar con las flechas cuando no entran todas
        filas.Measure(new Size(contenido.ActualWidth, double.PositiveInfinity));
        Opacidad(detalle, hay ? 1 : 0);
        Resorte.Animar((detalle, "alto"), nuevas.Count > 3 ? 46 : hay ? filas.DesiredSize.Height : 0, v => detalle.Height = Math.Max(0, v),
            desde: detalle.ActualHeight, rigidez: 260, alLlegar: () => { if (!hay) filas.Children.Clear(); });
    }

    // Un PDF que quedó igual. El nombre se corta si no entra; la razón, nunca. El mensaje entero sale al pasar por encima.
    static UIElement Fila(string nombre, string razon, string entero)
    {
        var derecha = new TextBlock { Text = razon, Margin = new(12, 0, 0, 0) };
        derecha.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        DockPanel.SetDock(derecha, Dock.Right);
        var izquierda = new TextBlock { Text = nombre, TextTrimming = TextTrimming.CharacterEllipsis };
        izquierda.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        return new DockPanel { Children = { derecha, izquierda }, ToolTip = $"{nombre}\n{entero}" };
    }

    static UIElement Nota(string texto)
    {
        var t = new TextBlock { Text = texto, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    void Rojo(bool si) =>
        bajada.SetResourceReference(TextBlock.ForegroundProperty, si ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");

    // La barra no salta: corre hasta el porcentaje nuevo. Y la prensa aprieta a medida que avanza.
    void Progreso(int p)
    {
        Resorte.Animar((progreso, "valor"), p, v => progreso.Value = v, rigidez: 120);
        Prensa(p / 100.0, rigidez: 200);
    }

    // Lo que queda del alto del fajo con la platina a fondo, que baja 6,5. Más no puede: el volante se mete
    // en el collar.
    const double FajoFino = 0.315;
    double fajo = 1; // el alto del fajo suelto: 1 entero, FajoFino ya achicado

    // avance: 0 con la platina arriba, 1 a fondo. El fajo pierde lo mismo que baja la platina, así nunca queda
    // un hueco entre los dos. Ya achicado se queda finito aunque la prensa se abra.
    void Prensa(double avance, double? desde = null, double velocidad = 0, double rigidez = 300, double rebote = 0, Action? alLlegar = null) =>
        Resorte.Animar((icono, "platina"), avance, v =>
        {
            platinaBaja.Y = 6.5 * v;
            fajoAlto.ScaleY = Math.Min(fajo, 1 - (1 - FajoFino) * v);
        }, desde, velocidad, rigidez, rebote, alLlegar);

    // Un problema sacude la tarjeta y lo dice en rojo: un rebote corto que dice «esto no».
    void Problema(string texto)
    {
        if (respuesta is null) // con una pregunta a la vista, alcanza con la sacudida: la pregunta se queda
        {
            Decir("Tira tus PDF aquí", texto, rojo: true);
            Reposo(conBajada: true);
        }
        Sacudir();
    }

    void Arrastre(DragEventArgs e)
    {
        dentro = true;
        var sirve = gs is not null && !working && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = sirve ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (sirve) Anticipar(true);
    }

    // Con archivos encima la tarjeta se levanta, los puntos del borde crecen hasta tocarse y la prensa se asoma. Si se van
    // sin soltar, todo vuelve a su lugar.
    void Anticipar(bool si)
    {
        if (si == anticipando) return;
        anticipando = si;
        Levantar();
        Resorte.Animar((borde, "hueco"), si ? 0 : 3, v =>
        {
            var hueco = Math.Clamp(v, 0, 7);
            borde.StrokeDashArray = bordeVivo.StrokeDashArray = hueco < 0.02 ? null : new DoubleCollection([7 - hueco, hueco]);
        }, rigidez: 300, reposo: 3);
        Opacidad(bordeVivo, si ? 1 : 0);
        Resorte.Animar((icono, "escala"), si ? 1.1 : 1, v => iconoEscala.ScaleY = v, rigidez: 420, rebote: 0.3, reposo: 1);
        Resorte.Animar((icono, "altura"), si ? -8 : 0, v =>
        {
            iconoAltura.Y = v;
            apoyo.Opacity = Math.Clamp(1 + v / 14, 0, 1); // más lejos del piso, sombra más tenue
        }, rigidez: 300, rebote: 0.3, reposo: 0);
    }

    // Al recibir los PDF entra un fajo entero, y la prensa aprieta una vez y vuelve.
    void Apretar()
    {
        Resorte.Animar((icono, "fajo"), 1, v => fajo = v, desde: fajo, rigidez: 900);
        Prensa(0, velocidad: 30, rigidez: 420, rebote: 0.45);
    }

    // Cuanto más se levanta la tarjeta, más sombra proyecta: con archivos encima, más que con el puntero.
    void Levantar()
    {
        Escalar(anticipando ? 1.02 : encima && respuesta is null ? 1.01 : 1);
    }

    void Escalar(double v) =>
        Resorte.Animar((tarjeta, "escala"), v, x =>
        {
            tarjetaEscala.ScaleX = tarjetaEscala.ScaleY = x;
            // La sombra sigue a la escala en el mismo resorte: de 0,985 (hundida) a 1,02 (bien arriba).
            var n = Math.Clamp((x - 0.985) / 0.035, 0, 1.2);
            sombra.BlurRadius = 4 + 18 * n;
            sombra.ShadowDepth = 1 + 6 * n;
            sombra.Opacity = 0.06 + 0.16 * n;
        }, rigidez: 500, rebote: 0.2);

    // Los botones de Windows solo cambian de tono. Estos además se acercan un punto al pasar y se hunden al apretar, con el
    // mouse o con el teclado. Se mueve lo de adentro: el RenderTransform del botón lo usan el latido y la entrada.
    static void Vivo(Button b)
    {
        void Mover(object? s, EventArgs e)
        {
            if (Resorte.Quieto || VisualTreeHelper.GetChildrenCount(b) == 0) return;
            var cuerpo = (FrameworkElement)VisualTreeHelper.GetChild(b, 0);
            if (cuerpo.RenderTransform is not TransformGroup g)
            {
                cuerpo.RenderTransformOrigin = new(0.5, 0.5);
                cuerpo.RenderTransform = g = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
            }
            var (escala, corrida) = ((ScaleTransform)g.Children[0], (TranslateTransform)g.Children[1]);
            Resorte.Animar((b, "hunde"), b.IsPressed ? 0.97 : 1, v => escala.ScaleX = escala.ScaleY = v, rigidez: 700, rebote: 0.3, reposo: 1);
            Resorte.Animar((b, "sube"), b.IsMouseOver && !b.IsPressed ? -1 : 0, v => corrida.Y = v, rigidez: 700, rebote: 0.3, reposo: 0);
        }
        b.MouseEnter += Mover;
        b.MouseLeave += Mover;
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(Button)).AddValueChanged(b, Mover);
    }

    static void Pulsar(UIElement el, ScaleTransform escala, double v) =>
        Resorte.Animar((el, "pulso"), v, x => escala.ScaleX = escala.ScaleY = x, rigidez: 500, rebote: 0.3, reposo: 1);

    // WPF no dice si le puso puntos suspensivos a un texto: se mide uno igual, sin límite de ancho.
    static bool Cortado(TextBlock t)
    {
        var suelto = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight };
        suelto.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return suelto.DesiredSize.Width > t.ActualWidth;
    }

    // Los textos de la tarjeta no cambian de golpe: el nuevo aparece subiendo un poco sobre el anterior, y el renglón cambia
    // de tamaño y de alto de a poco. Sin eso, con cada renglón de más la prensa pegaba un salto.
    void Poner(TextBlock t, string texto, double letra, bool entra = true)
    {
        Resorte.Olvidar((t, "tamaño")); // si estaba rodando un número, este texto lo reemplaza
        var (alto, antes, cambia) = (t.ActualHeight, t.FontSize, t.Text != texto);
        t.Text = texto;
        t.FontSize = letra;
        if (alto > 0)
        {
            Resorte.Animar((t, "alto"), Repartir(t, contenido.ActualWidth), v => t.Height = Math.Max(0, v), desde: alto, rigidez: 260, rebote: 0.1);
            // Un texto que entra ya viene con su tamaño: uno de cuatro renglones, con la letra grande del anterior, no entraba.
            Resorte.Animar((t, "letra"), letra, v => t.FontSize = v, desde: cambia && entra ? letra : antes, rigidez: 260, rebote: 0.1);
        }
        if (cambia && entra) Aparecer(t, (TranslateTransform)t.RenderTransform, desdeY: 6);
    }

    // Devuelve el alto que pide el texto. Si va en varios renglones, además los empareja, con el ancho más angosto que no
    // agrega otro: WPF llena los primeros y deja una palabra sola en el último.
    static double Repartir(TextBlock t, double ancho)
    {
        double Alto(double maximo)
        {
            t.MaxWidth = maximo;
            t.Measure(new Size(ancho, double.PositiveInfinity));
            return t.DesiredSize.Height - t.Margin.Top;
        }
        t.Height = double.NaN;
        var alto = Alto(double.PositiveInfinity);
        if (alto < 2 * t.FontSize) return alto; // uno solo: sin límite, porque el número que rueda cambia de largo
        var (entra, no) = (ancho, ancho / 2);
        while (entra - no > 2)
        {
            var medio = (entra + no) / 2;
            if (Alto(medio) > alto) no = medio;
            else entra = medio;
        }
        return Alto(entra);
    }

    // El PDF achicado sale de la prensa y vuela a «mostrar ahora», que late al recibirlo.
    void Volar()
    {
        if (Resorte.Quieto) return;
        var papel = Papel();
        capa.Children.Add(papel);
        var desde = icono.TranslatePoint(new Point(49, 77), capa); // el fajo, abajo de la platina
        var clave = (papel, "t");
        var llego = false;
        Resorte.Animar(clave, 1, t =>
        {
            // El destino se mide en cada cuadro: el botón todavía está subiendo a su lugar.
            var hasta = mostrar.TranslatePoint(new Point(mostrar.ActualWidth / 2, mostrar.ActualHeight / 2), capa);
            var cima = new Point((desde.X + hasta.X) / 2 + 40, Math.Min(desde.Y, hasta.Y) - 30);
            var u = 1 - t;
            var x = u * u * desde.X + 2 * u * t * cima.X + t * t * hasta.X;
            var y = u * u * desde.Y + 2 * u * t * cima.Y + t * t * hasta.Y;
            var e = 1 - 0.45 * t;
            var alto = e * Math.Min(1, 0.15 + 3 * t); // sale chata como el fajo y se endereza al levantar vuelo
            papel.RenderTransform = new MatrixTransform(e, 0, 0, alto, x - 9 * e, y - 11 * alto);
            papel.Opacity = t < 0.85 ? 1 : (1 - t) / 0.15;
            // Late cuando la hoja lo toca. En alLlegar latía medio segundo tarde: el resorte sigue asentándose
            // cuando la hoja ya no se ve.
            if (llego || t < 0.93) return;
            llego = true;
            Resorte.Animar((mostrar, "latido"), 1, v => mostrarEscala.ScaleX = mostrarEscala.ScaleY = v, velocidad: 2.5, rigidez: 500, rebote: 0.5);
        }, desde: 0, rigidez: 70, alLlegar: () =>
        {
            capa.Children.Remove(papel);
            Resorte.Olvidar(clave);
        });
    }

    // Una hoja chiquita con la pestaña roja del PDF del ícono.
    Grid Papel() => new()
    {
        Width = 18, Height = 22,
        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1.5, Opacity = 0.25 },
        Children =
        {
            new Border { Background = new SolidColorBrush(Color.FromRgb(0xF7, 0xF4, 0xED)), CornerRadius = new(2), BorderThickness = new(0.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)) },
            new Border { Width = 10, Height = 6, Margin = new(0, 0, 2.5, 3), CornerRadius = new(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = (Brush)FindResource("Rojo") }
        }
    };

    // Lo que se borra va a parar a la cruz que se tocó: el número viaja hasta ella achicándose, y recién
    // entonces la cruz se va.
    void Borrar(bool enfocar = true)
    {
        Resorte.Olvidar((target, "mb")); // un atajo recién tocado sigue rodando, y volvería a escribir el número
        var texto = target.Text;
        // Antes de vaciar el campo: si no, UpdateModeUi saca la cruz antes de que llegue el número.
        borrando = texto.Length > 0 && !Resorte.Quieto;
        target.Clear();
        if (enfocar) target.Focus();
        if (!borrando) return;
        var numero = new TextBlock { Text = texto, FontSize = target.FontSize, FontFamily = target.FontFamily };
        numero.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        numero.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        capa.Children.Add(numero);
        // Donde estaba el número: alineado a la derecha, antes del lugar que el Padding le deja a la cruz.
        var desde = target.TranslatePoint(new Point(target.ActualWidth - target.Padding.Right - numero.DesiredSize.Width - 2,
            (target.ActualHeight - numero.DesiredSize.Height) / 2), capa);
        var hasta = borrar.TranslatePoint(new Point(borrar.ActualWidth / 2, borrar.ActualHeight / 2), capa);
        var clave = (numero, "t");
        var llego = false;
        Resorte.Animar(clave, 1, t =>
        {
            var e = 1 - 0.85 * t;
            var w = numero.DesiredSize.Width * e;
            var h = numero.DesiredSize.Height * e;
            var cx = desde.X + numero.DesiredSize.Width / 2 + (hasta.X - desde.X - numero.DesiredSize.Width / 2) * t;
            var cy = desde.Y + numero.DesiredSize.Height / 2 + (hasta.Y - desde.Y - numero.DesiredSize.Height / 2) * t;
            numero.RenderTransform = new MatrixTransform(e, 0, 0, e, cx - w / 2, cy - h / 2);
            numero.Opacity = 1 - t * t;
            // La cruz se va cuando el número la toca. En alLlegar esperaba 300 ms de más, como el latido de Volar.
            if (llego || t < 0.93) return;
            llego = true;
            borrando = false;
            UpdateModeUi();
        }, desde: 0, rigidez: 260, alLlegar: () =>
        {
            capa.Children.Remove(numero);
            Resorte.Olvidar(clave);
        });
    }

    void Sacudir() =>
        Resorte.Animar((tarjeta, "corrida"), 0, v => tarjetaCorrida.X = v, velocidad: 700, rigidez: 900, rebote: 0.85);

    // ---- Ghostscript ----

    // true si hay un Ghostscript para usar. Si falta o es una versión vieja, pide en la tarjeta instalar el oficial.
    async Task<bool> EnsureGhostscript()
    {
        gs ??= Ghostscript.Find();
        var version = gs is null ? null : Ghostscript.VersionOf(gs);
        if (gs is not null && (updateOffered || version is null || version >= Ghostscript.MinSafe)) return true;

        updateOffered = true;
        // Los botones van con su nombre: el asistente de Ghostscript sale en inglés también en un Windows en español.
        const string Pasos = "Windows te pedirá permiso: aprieta Sí. El instalador está en inglés: aprieta Next, I Agree, Install y Finish.";
        const string Falta = $"Instalar Ghostscript, que es el que achica los PDF. {Pasos}";
        var instalar = gs is null
            ? await Preguntar("Falta un paso", Falta, "instalar Ghostscript", null)
            : await Preguntar("Tu Ghostscript es viejo", $"La versión {version} tiene fallas de seguridad conocidas. {Pasos}", "instalar la nueva", "ahora no");
        while (instalar)
        {
            working = true; // hasta que termine, ni otro clic en la tarjeta ni un reinicio por la actualización
            // Los pasos quedan a la vista mientras baja: el permiso de Windows recién aparece un rato después.
            Trabajo(cancelable: false);
            var fallo = await InstalarGhostscript();
            working = false;
            if (fallo is null) break;
            if (gs is null)
            {
                while (!await Preguntar("Instalación incompleta", fallo, "probar de nuevo", "descarga oficial", error: true)) DescargaOficial();
                gs = Ghostscript.Find(); // pudo instalarlo a mano, desde la página
                instalar = gs is null;
                if (instalar) Decir("Falta un paso", Falta); // si no, descargaba con el error todavía en rojo
            }
            else
            {
                if (await Preguntar("Instalación incompleta", fallo, "descarga oficial", "ahora no", error: true)) DescargaOficial();
                break;
            }
        }
        Reposo();
        return true;
    }

    static void DescargaOficial() => Process.Start(new ProcessStartInfo(GhostscriptPage) { UseShellExecute = true });

    // null si quedó instalado; si no, qué pasó.
    async Task<string?> InstalarGhostscript()
    {
        estado.Text = "buscando el instalador…";
        Progreso(0);
        string? installer = null;
        try
        {
            if (await GetGhostscriptInstaller() is not { } asset) return "No encontré un instalador compatible.";

            estado.Text = asset.note;
            installer = await DownloadFile(asset.url, asset.name);
            if (!Authenticode.IsSignedBy(installer, "Artifex"))
                return "El instalador descargado no tiene una firma digital válida de Artifex, así que no lo ejecuté.";

            estado.Text = "instalando Ghostscript…";
            var bien = await RunInstaller(installer);

            // Manda que haya quedado, y no con qué código salió el instalador: una de 150 veces se cayó al cerrarse, con todo
            // ya instalado, y la app decía que no lo había podido ejecutar.
            if (Instalado() is not { } nuevo) return bien ? "La instalación terminó, pero no encontré Ghostscript." : "No se pudo ejecutar el instalador.";
            gs = nuevo;
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or HttpIOException or TaskCanceledException)
        {
            return "No pude descargarlo: revisa tu conexión a internet.";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
        finally
        {
            try { if (installer is not null) File.Delete(installer); } catch { }
        }
    }

    // El que se acaba de instalar. Al cambiar uno viejo, hasta que termina Find sigue encontrando el viejo.
    static string? Instalado() =>
        Ghostscript.Find() is { } hay && !(Ghostscript.VersionOf(hay) < Ghostscript.MinSafe) ? hay : null;

    static async Task<(string url, string name, string note)?> GetGhostscriptInstaller()
    {
        using var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AchicarPDF");
        using var doc = JsonDocument.Parse(await client.GetStringAsync(GhostscriptApi));
        var assets = doc.RootElement.GetProperty("assets").EnumerateArray()
            .Select(a => new
            {
                Name = a.GetProperty("name").GetString() ?? "",
                Url = a.GetProperty("browser_download_url").GetString() ?? ""
            })
            .Where(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var arch = RuntimeInformation.OSArchitecture;
        var asset = arch == Architecture.X86
            ? assets.FirstOrDefault(a => a.Name.EndsWith("w32.exe", StringComparison.OrdinalIgnoreCase))
            : arch == Architecture.Arm64
                ? assets.FirstOrDefault(a => a.Name.Contains("arm64", StringComparison.OrdinalIgnoreCase) || a.Name.Contains("aarch64", StringComparison.OrdinalIgnoreCase))
                : assets.FirstOrDefault(a => a.Name.EndsWith("w64.exe", StringComparison.OrdinalIgnoreCase));

        asset ??= assets.FirstOrDefault(a => a.Name.EndsWith("w64.exe", StringComparison.OrdinalIgnoreCase));
        if (asset is null) return null;

        var note = arch == Architecture.Arm64 && !asset.Name.Contains("arm", StringComparison.OrdinalIgnoreCase)
            ? "descargando x64 para Windows ARM…"
            : $"descargando {asset.Name}…";
        return (asset.Url, asset.Name, note);
    }

    async Task<string> DownloadFile(string url, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), name);
        using var client = new HttpClient();
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength;
        await using var input = await response.Content.ReadAsStreamAsync();
        await using var output = File.Create(path);
        var buffer = new byte[81920];
        long readTotal = 0;
        int read, ultimo = -1;
        while ((read = await input.ReadAsync(buffer)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read));
            readTotal += read;
            if (total is not long t || t <= 0) continue;
            var p = (int)(readTotal * 100 / t);
            if (p == ultimo) continue; // llegan miles de pedazos con el mismo porcentaje
            ultimo = p;
            estado.Text = $"descargando Ghostscript {p}%";
            Progreso(p);
        }
        return path;
    }

    static async Task<bool> RunInstaller(string path)
    {
        try
        {
            // ponytail-keep: sin /S. Artifex lo desactivó a propósito desde Ghostscript 10.01.0: con /S el asistente
            // se abre igual (probado con 10.08 en Windows 11 ARM), así que la tarjeta dice qué botones apretar.
            var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "runas" });
            if (process is null) return false;
            // ponytail-keep: esperar solo a que termine no alcanza. En una de 30 instalaciones quedó vivo después del último
            // OK, sin ninguna ventana, y la app seguía en «instalando Ghostscript…» para siempre. Si Ghostscript ya está y el
            // instalador no muestra nada por cinco segundos, terminó.
            var fin = process.WaitForExitAsync();
            for (var quieto = 0; quieto < 5 && await Task.WhenAny(fin, Task.Delay(1000)) != fin;)
            {
                process.Refresh();
                quieto = process.MainWindowHandle == 0 && Instalado() is not null ? quieto + 1 : 0;
            }
            var ok = !process.HasExited || process.ExitCode == 0;
            process.Dispose();
            return ok;
        }
        catch
        {
            return false;
        }
    }

    // ---- La flecha de actualizar ----

    async Task BuscarActualizacion(bool manual)
    {
        if (buscando) return;
        buscando = true;
        Girar(true);
        try
        {
            var nueva = await Actualizador.Buscar();
            if (nueva is null)
            {
                if (manual)
                {
                    Girar(false);
                    Tildar();
                    Burbuja($"Ya tienes la última versión ({Actualizador.Actual})");
                }
                return;
            }
            Girar(false);
            var ultimo = -1;
            nuevoExe = await Actualizador.Descargar(nueva, new Progress<int>(p =>
            {
                if (p == ultimo) return; // el progreso llega cientos de veces con el mismo porcentaje
                ultimo = p;
                Anillo(p / 100.0);
            }));
            Estirar();
            actualizar.ToolTip = $"La versión {nueva.Version} ya está descargada";
        }
        catch (UnauthorizedAccessException) when (manual)
        {
            // La carpeta del programa no deja escribir (Archivos de programa, por ejemplo): a mano.
            Process.Start(new ProcessStartInfo(Actualizador.Pagina) { UseShellExecute = true });
            Burbuja("Baja la versión nueva de la página que se abrió");
        }
        catch (Exception) when (manual)
        {
            Burbuja("No pude buscar actualizaciones");
        }
        catch { } // la búsqueda al abrir es silenciosa: sin internet, no molesta
        finally
        {
            buscando = false;
            Girar(false);
            if (nuevoExe is null) Opacidad(anillo, 0);
        }
    }

    // Mientras busca, la flecha gira: lo único lineal, porque gira sin parar. Al terminar no frena en seco:
    // completa la vuelta con resorte.
    void Girar(bool si)
    {
        if (si && !Resorte.Quieto)
        {
            giro.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
            return;
        }
        var angulo = giro.Angle;
        giro.BeginAnimation(RotateTransform.AngleProperty, null);
        Resorte.Animar((giro, "angulo"), Math.Ceiling(angulo / 360) * 360, v => giro.Angle = v, desde: angulo, rigidez: 120);
    }

    // La descarga llena un anillo alrededor de la flecha.
    void Anillo(double fraccion)
    {
        // StrokeDashArray se mide en grosores de trazo: la circunferencia completa es π·(28 − 2)/2.
        var vuelta = Math.PI * 13;
        anillo.StrokeDashArray = new DoubleCollection([vuelta * fraccion, vuelta]);
        if (anillo.Opacity < 1) Opacidad(anillo, 1);
    }

    // Descargada la versión nueva, la flecha se estira ahí mismo hasta decir «Reiniciar para actualizar».
    void Estirar()
    {
        AutomationProperties.SetName(actualizar, "Reiniciar para actualizar");
        actualizarTexto.Visibility = Visibility.Visible; // hasta acá no: transparente, un lector de pantalla lo leía igual
        actualizarTexto.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Resorte.Animar((actualizarCaja, "ancho"), actualizarTexto.DesiredSize.Width, v => actualizarCaja.Width = v, desde: 32, rigidez: 260, rebote: 0.15);
        Opacidad(actualizarAcento, 1);
        Opacidad(actualizarTexto, 1);
        Opacidad(anillo, 0);
        flecha.SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
    }

    // «Ya tienes la última»: la flecha se vuelve tilde un momento y vuelve a ser flecha.
    void Tildar()
    {
        void Cambiar(string glifo)
        {
            flecha.Text = glifo;
            Resorte.Animar((flecha, "escala"), 1, v => flechaEscala.ScaleX = flechaEscala.ScaleY = v, desde: 0.4, rigidez: 420, rebote: 0.4);
        }
        Cambiar(Tilde);
        Luego(1800, () => Cambiar(Flecha));
    }

    // Los avisos de la flecha salen de la flecha misma y vuelven a ella.
    void Burbuja(string texto)
    {
        var letra = new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        letra.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var escala = new ScaleTransform(0.6, 0.6);
        var b = new Border
        {
            CornerRadius = new(8), Padding = new(12, 8, 12, 8), BorderThickness = new(1), MaxWidth = 300, Child = letra,
            RenderTransformOrigin = new(1, 0), RenderTransform = escala, Opacity = 0,
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.18 }
        };
        b.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorTertiaryBrush");
        b.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        capa.Children.Add(b);
        b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var esquina = actualizar.TranslatePoint(new Point(actualizar.ActualWidth, actualizar.ActualHeight + 6), capa);
        Canvas.SetLeft(b, esquina.X - b.DesiredSize.Width);
        Canvas.SetTop(b, esquina.Y);
        Resorte.Animar((b, "escala"), 1, v => escala.ScaleX = escala.ScaleY = v, desde: 0.6, rigidez: 380, rebote: 0.2);
        Opacidad(b, 1, desde: 0);
        Luego(2600, () =>
        {
            Resorte.Animar((b, "escala"), 0.6, v => escala.ScaleX = escala.ScaleY = v, rigidez: 380);
            Opacidad(b, 0, alTerminar: () =>
            {
                capa.Children.Remove(b);
                Resorte.Olvidar((b, "escala"));
                Resorte.Olvidar((b, "opacidad"));
            });
        });
    }

    void Reiniciar()
    {
        if (working) return; // no cortar un PDF a la mitad
        try
        {
            Actualizador.Reemplazar(nuevoExe!);
            Close();
        }
        catch
        {
            Burbuja("No pude reiniciar: cierra y abre el programa");
        }
    }

    // ---- Movimiento ----

    // Lo que no viene de ningún lado entra con lo que lo trae: sube o baja un poco mientras aparece.
    void Aparecer(FrameworkElement el, TranslateTransform corrida, double desdeY)
    {
        corrida.Y = Resorte.Quieto ? 0 : desdeY;
        Opacidad(el, 1, desde: 0);
        Resorte.Animar((el, "y"), 0, v => corrida.Y = v, desde: desdeY, rigidez: 260, rebote: 0.2);
    }

    // Con «Efectos de animación» apagado, lo que entra o sale se funde en vez de deslizarse. Antes de mostrarse la ventana
    // no se funde nada: al abrir, cada cosa ya está como quedó.
    void Opacidad(UIElement el, double destino, double? desde = null, Action? alTerminar = null, double rigidez = 240)
    {
        if (Resorte.Quieto && IsLoaded)
        {
            var a = new DoubleAnimation(destino, TimeSpan.FromMilliseconds(160));
            if (desde is double d) a.From = d;
            if (alTerminar is not null) a.Completed += (_, _) => alTerminar();
            el.BeginAnimation(OpacityProperty, a);
            return;
        }
        el.BeginAnimation(OpacityProperty, null);
        Resorte.Animar((el, "opacidad"), destino, v => el.Opacity = Math.Clamp(v, 0, 1), desde: desde, rigidez: rigidez, alLlegar: alTerminar,
            reposo: IsLoaded ? el.Opacity : null);
    }

    static void Luego(int ms, Action accion)
    {
        if (ms <= 0) { accion(); return; }
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            accion();
        };
        t.Start();
    }

    // "Enviar a → Achicar PDF" en el menú del Explorador. Se rehace en cada inicio por si el .exe cambió de lugar.
    static void AddToSendTo()
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var link = shell.CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "Achicar PDF.lnk"));
            link.TargetPath = Environment.ProcessPath;
            link.Save();
        }
        catch { } // si una política bloquea WScript, solo falta el atajo
    }

    static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / 1024d / 1024d:0.0} MB"
            : $"{Math.Max(1, bytes / 1024)} KB";
}
