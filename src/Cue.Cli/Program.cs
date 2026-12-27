using System.Text;
using Cue.Core;

var utf8 = new UTF8Encoding(false);
Console.OutputEncoding = utf8;
Console.InputEncoding = utf8;
var settings = Settings.Load();
var rest = string.Join(' ', args.Skip(1));
switch (args.FirstOrDefault())
{
    case "mcp":
        using (var store = new Store(settings)) new McpServer(store, settings).Serve(Console.In, Console.Out);
        return 0;
    case "import":
        using (var store = new Store(settings)) { foreach (var line in Importers.Run(store, settings)) Console.WriteLine(line); Console.WriteLine($"{store.Count()} items stored"); }
        return 0;
    case "search" when rest.Length > 0:
        using (var store = new Store(settings))
            foreach (var h in Search.Run(store, QueryParser.Free(rest, DateTimeOffset.Now), settings, DateTimeOffset.Now, 8))
                Console.WriteLine($"{h.Score:0.00}  {h.Item.Title}\n      {h.Item.Url}");
        return 0;
    case "offer" when rest.Length > 0:
        using (var store = new Store(settings))
            Console.WriteLine(Search.Offer(store, rest, settings, DateTimeOffset.Now) is { } o ? $"{o.Score:0.00} {Search.Insertion(o.Item)}" : "(silent)");
        return 0;
    case "stats":
        using (var store = new Store(settings)) Console.WriteLine($"web {store.Count("web")}, app {store.Count("app")}, prompt {store.Count("prompt")}\n{Store.DefaultPath}");
        return 0;
    case "clear" when rest == "--yes":
        using (var store = new Store(settings)) store.Clear();
        Console.WriteLine("Everything is forgotten.");
        return 0;
    default:
        Console.Error.WriteLine("cue mcp | import | search <words> | offer <prompt> | stats | clear --yes");
        return 2;
}
