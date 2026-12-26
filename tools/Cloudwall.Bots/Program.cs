using Cloudwall.Bots;

return args switch
{
    ["proxy", ..] => LagProxy.Run(new Options(args[1..])),
    ["trade", ..] => TradeTest.Run(new Options(args[1..])),
    ["count", ..] => TradeTest.Count(new Options(args[1..])),
    _ => LoadTest.Run(new Options(args)),
};
