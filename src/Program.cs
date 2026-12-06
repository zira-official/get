using System;

namespace GET;

internal static class Program
{
    private const string Version = "2.0.1";

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            ShowHelp();
            return 0;
        }

        switch (args[0].ToLowerInvariant())
        {
            case "version":
            case "--version":
                Console.WriteLine($"GET {Version}");
                return 0;
            default:
                Console.WriteLine("Este ejecutable C# es el nucleo opcional de GET.");
                Console.WriteLine("Usa el lanzador get.cmd para los comandos de Windows.");
                ShowHelp();
                return 0;
        }
    }

    private static void ShowHelp()
    {
        Console.WriteLine($"GET {Version} - Gestor de aplicaciones para Windows");
        Console.WriteLine("El lanzador CMD/PowerShell funciona sin .NET.");
        Console.WriteLine("Ejecuta get help para ver todos los comandos.");
    }
}
