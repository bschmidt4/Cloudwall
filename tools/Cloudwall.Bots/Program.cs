using Cloudwall.Bots;

if (args is ["proxy", ..])
    return LagProxy.Run(new Options(args[1..]));
return LoadTest.Run(new Options(args));
