using System;
using System.Threading;
using System.Windows.Forms;
using ClienteHospital;

namespace ClienteHospital
{
    internal static class Program
    {
        private static Mutex? _mutex;

        [STAThread]
        static void Main()
        {
            // Evita abrir múltiples copias del chat en la misma sesión de Windows
            _mutex = new Mutex(true, "ChatHospitalPediatricoTray_UnicaInstancia", out bool esNuevaInstancia);

            if (!esNuevaInstancia)
            {
                MessageBox.Show(
                    "El Chat del Hospital ya está abierto.\nBúscalo al lado del reloj de Windows (abajo a la derecha).",
                    "Chat Hospital Pediátrico",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            ApplicationConfiguration.Initialize();
            Application.Run(new Form1());
        }
    }
}