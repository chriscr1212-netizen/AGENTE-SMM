using System;
using System.Threading;
using System.Windows.Forms;

namespace Agente
{
    internal static class Program
    {
        // Creamos un candado único en la memoria de Windows para que solo haya 1 Agente vivo
        static Mutex mutex = new Mutex(true, "{NSGROUP-RMM-AGENTE-UNICO-12345}");

        [STAThread]
        static void Main(string[] args)
        {
            // Si el candado ya está en uso (el programa ya está abierto), nos cerramos en silencio
            if (!mutex.WaitOne(TimeSpan.Zero, true))
            {
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Le pasamos los argumentos por si viene del Watchdog o inició de cero
            Application.Run(new Form1(args));

            // Liberamos el candado al cerrar (si es que se cierra legalmente)
            mutex.ReleaseMutex();
        }
    }
}