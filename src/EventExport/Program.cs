return EventExport.Run(args);

internal static partial class EventExport
{
    public static int Run(string[] args)
    {
        try
        {
            var options = Options.Parse(args);
            if (options.ShowHelp)
            {
                Options.PrintHelp(Console.Out);
                return 0;
            }

            if (options.ShowVersion)
            {
                Options.PrintVersion(Console.Out);
                return 0;
            }

            return Inspect(options);
        }
        catch (OptionException ex)
        {
            Console.Error.WriteLine($"Argument error: {ex.Message}");
            Console.Error.WriteLine("Run with --help for usage.");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed: {ex}");
            return 3;
        }
    }
}
