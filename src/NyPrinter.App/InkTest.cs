using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NyPrinter.App;

/// <summary>Quatre aplats de 1 cm (cyan, magenta, jaune, noir), envoyés directement au spooler Windows.</summary>
public static class InkTest
{
    private const double k_Centimeter = 96 / 2.54; // unités WPF (1/96 de pouce)

    // Ces ports demandent un nom de fichier ou n'impriment rien sur papier.
    public static bool IsVirtual(string port) =>
        new[] { "PORTPROMPT:", "FILE:", "nul:", "XPSPort:", "SHRFAX:" }
            .Any(p => port.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    public static void Print(string printer)
    {
        using var server = new LocalPrintServer();
        using var queue = server.GetPrintQueue(printer);

        var dialog = new PrintDialog { PrintQueue = queue }; // ShowDialog n'est pas appelé.
        var ticket = dialog.PrintTicket;
        ticket.OutputColor = OutputColor.Color;
        dialog.PrintTicket = ticket;

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var brushes = new[] { Brushes.Cyan, Brushes.Magenta, Brushes.Yellow, Brushes.Black };
            for (var i = 0; i < brushes.Length; i++)
            {
                context.DrawRectangle(brushes[i], null,
                    new Rect(48 + i * k_Centimeter * 1.5, 48, k_Centimeter, k_Centimeter));
            }
        }

        dialog.PrintVisual(visual, "NyPrinter - Test des encres");
    }
}
