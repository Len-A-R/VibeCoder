using System.Net;
using VibeCoder;
using VibeCoder.Runtime;
using VibeCoder.Server;

if(args.Length==0||args.Contains("--help"))
{
    Console.WriteLine("VibeCoder.Server <folder> [--listen <IP>] [--port <port>] [--allow-changes] [--allow-git] [--data <folder>]");
    return 0;
}
string Option(string flag,string fallback)
{
    var i=Array.IndexOf(args,flag);
    return i<0?fallback:i+1<args.Length?args[i+1]:throw new ArgumentException("Укажите значение "+flag);
}
try
{
    if(args is ["--map-mcp",var pipe])return await MapMcp.Relay(pipe);
    if(args[0]=="--desktop")
    {
        bool paired=args is [_,_,_,"--paired"];
        if(!Console.IsInputRedirected||!Console.IsOutputRedirected||!paired&&args.Length!=3)return 2;
        var endpoint=new DesktopEndpoint();
        var identity=paired?await endpoint.ReadIdentity():null;
        await using var relay=new WorkspaceServer(endpoint,IPAddress.Parse(args[1]),int.Parse(args[2]),identity,paired);
        await relay.Start();
        await endpoint.Pump(new(relay.Connection(),relay.Connection(true),relay.Identity));
        return 0;
    }
    var ip=IPAddress.Parse(Option("--listen","127.0.0.1"));
    if(ip.Equals(IPAddress.Any)||ip.Equals(IPAddress.IPv6Any))throw new ArgumentException("Выберите один IP-адрес сетевого интерфейса.");
    var port=int.Parse(Option("--port","58439"));
    var settings=new Preferences{Folder=Path.GetFullPath(args[0])};
    Platform.DataDirectory=Path.GetFullPath(Option("--data",Path.Combine(Platform.DataDirectory,"Host")));
    Directory.CreateDirectory(Platform.DataDirectory);
    var secrets=new Dictionary<string,string>();
    string Take(string name)
    {
        string key=Environment.GetEnvironmentVariable(name)??"";
        Environment.SetEnvironmentVariable(name,null);
        return key;
    }
    foreach(var agent in Protocol.Agents)secrets[Api.Key(agent)]=Take("VIBECODER_"+agent.ToUpperInvariant()+"_KEY");
    settings.Jira=Take("VIBECODER_JIRA_URL");settings.User=Take("VIBECODER_JIRA_USER");
    settings.JiraAuth=settings.User==""?"Bearer":"Basic";
    secrets[Platform.JiraKey(settings)]=Take("VIBECODER_JIRA_TOKEN");
    Platform.ReadSecret=name=>secrets.GetValueOrDefault(name,"");
    await using var service=new WorkspaceService(Platform.DataDirectory,settings,args.Contains("--allow-changes"))
        {ShareGit=args.Contains("--allow-git")};
    await using var server=new WorkspaceServer(service,ip,port);
    await server.Start();
    Console.WriteLine("VibeCoder · "+settings.Folder);
    Console.WriteLine("Строки подключения дают доступ к проекту до остановки службы. Не публикуйте их.");
    Console.WriteLine("Управление\n"+server.Connection());
    Console.WriteLine("Только просмотр\n"+server.Connection(true));
    Console.WriteLine("Остановить службу и отозвать доступ · Ctrl+C");
    await server.Wait();
    return 0;
}
catch(Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
