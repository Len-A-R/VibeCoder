using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace VibeCoder;

internal static class DeviceFirewall
{
    internal const int Port=58439;
    internal static string? Subnet(string ip,int prefix)
    {
        if(!IPAddress.TryParse(ip,out var address)||address.AddressFamily!=AddressFamily.InterNetwork||
            address.ToString()!=ip||prefix is <8 or >32)return null;
        var b=address.GetAddressBytes();
        int min=b[0]==10?8:b[0]==172&&b[1] is >=16 and <=31?12:b[0]==192&&b[1]==168?16:33;
        if(prefix<min)return null;
        for(int i=0;i<4;i++)b[i]&=(byte)(255<<(8-Math.Clamp(prefix-i*8,0,8)));
        return new IPAddress(b)+"/"+prefix;
    }
    internal static string? Network(string ip)
    {
        foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(adapter.OperationalStatus!=OperationalStatus.Up)continue;
            try
            {
                foreach(var u in adapter.GetIPProperties().UnicastAddresses)
                    if(u.Address.ToString()==ip)return Subnet(ip,u.PrefixLength);
            }
            catch(NetworkInformationException){}
        }
        return null;
    }
    internal static bool Listening(string ip)=>IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
        .Any(e=>e.Port==Port&&(e.Address.ToString()==ip||e.Address.Equals(IPAddress.Any)||e.Address.Equals(IPAddress.IPv6Any)));

    // No script file, remote input, user profile or execution policy override.
    static async Task<int> Execute(string script,bool admin)
    {
        var system=Environment.GetFolderPath(Environment.SpecialFolder.System);
        var info=new ProcessStartInfo(Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe")){
            WorkingDirectory=system,UseShellExecute=admin,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        if(admin)info.Verb="runas";
        foreach(var arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",script})info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Не удалось запустить проверку Windows.");
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45));
        return process.ExitCode;
    }

    internal static async Task<string?> BlockedPeer(string ip)
    {
        if(Subnet(ip,32)==null)return null;
        // Only the most recent source address on this listener, never traffic contents.
        int value=await Execute($$$"""
            $ErrorActionPreference='Stop'
            [xml]$data=(& "$env:windir\System32\netsh.exe" wfp show netevents file=- protocol=6 localaddr={{{ip}}} localport=58439 | Out-String)
            foreach($event in $data.SelectNodes('//*[header/remoteAddrV4]') | Sort-Object {$_.header.timeStamp} -Descending){
                if($event.type -notlike '*CLASSIFY_DROP' -or [datetime]$event.header.timeStamp -lt (Get-Date).AddMinutes(-5)){continue}
                $a=[ipaddress]$event.header.remoteAddrV4
                exit ([BitConverter]::ToInt32($a.GetAddressBytes(),0))
            }
            exit 0
            """,true);
        var remote=new IPAddress(BitConverter.GetBytes(value)).ToString();
        return Subnet(remote,32)==null?null:remote;
    }

    internal enum Result { Missing=10,Allowed,Untrusted,Managed,Blocked,UserBlock,Disabled,NoNetwork,Failed }
    internal static async Task<Result> Check(string ip,string subnet,string executable,bool install=false,bool replaceBlock=false)
    {
        var parts=subnet.Split('/');
        if(Subnet(ip,32)==null||parts.Length!=2||!int.TryParse(parts[1],out var prefix)||Subnet(parts[0],prefix)!=subnet||
            Path.GetFileName(executable)!="VibeCoder.Server.exe"||!File.Exists(executable))return Result.NoNetwork;
        var exe=Path.GetFullPath(executable).Replace("'","''");
        var script=$$$"""
            $ErrorActionPreference='Stop'
            $ip='{{{ip}}}'
            $exe='{{{exe}}}'
            $subnet='{{{subnet}}}'
            $install={{{(install?1:0)}}}
            $replace={{{(replaceBlock?1:0)}}}
            $nic=Get-NetIPAddress -IPAddress $ip -AddressFamily IPv4 -ErrorAction SilentlyContinue
            if(!$nic){exit 17}
            $network=Get-NetConnectionProfile -InterfaceIndex $nic.InterfaceIndex -ErrorAction SilentlyContinue
            if(@($network).Count -ne 1 -or $network.NetworkCategory -ne 'Private'){exit 12}
            $profile=Get-NetFirewallProfile -PolicyStore ActiveStore -Name Private
            if($profile.Enabled -ne 'True'){exit 16}
            if($profile.AllowLocalFirewallRules -eq 'False' -or $profile.AllowInboundRules -eq 'False'){exit 13}
            function Covers([string[]]$entries,[string]$ipText,[int]$prefix){
                foreach($entry in $entries){
                    if($entry -eq 'Any'){return $true}
                    $values=$entry.Split('/')
                    $base=$null
                    if(![ipaddress]::TryParse($values[0],[ref]$base) -or $base.AddressFamily -ne 'InterNetwork'){continue}
                    $bits=32
                    if($values.Length -gt 1){
                        if($values[1].Contains('.')){
                            $bits=0
                            foreach($part in ([ipaddress]$values[1]).GetAddressBytes()){$bits+=([convert]::ToString($part,2).Replace('0','')).Length}
                        }else{$bits=[int]$values[1]}
                    }
                    if($bits -gt $prefix){continue}
                    $dest=([ipaddress]$ipText).GetAddressBytes()
                    $bytes=$base.GetAddressBytes()
                    $same=$true
                    for($i=0;$i -lt $bits;$i++){
                        $j=$i -shr 3
                        if(($bytes[$j] -bxor $dest[$j]) -band (128 -shr ($i%8))){$same=$false;break}
                    }
                    if($same){return $true}
                }
                return $false
            }
            $allowed=$false
            $blocks=@()
            $apps=Get-NetFirewallApplicationFilter -PolicyStore ActiveStore -Program $exe -ErrorAction SilentlyContinue
            foreach($app in $apps){
                foreach($rule in ($app|Get-NetFirewallRule)){
                    if($rule.Enabled -ne 'True' -or $rule.Direction -ne 'Inbound' -or
                        ($rule.Profile -ne 'Any' -and !([int]$rule.Profile -band 2))){continue}
                    $port=$rule|Get-NetFirewallPortFilter
                    if($port.Protocol -notin 'TCP','Any','6'){continue}
                    if($rule.Action -eq 'Block'){
                        if($rule.PolicyStoreSourceType -ne 'Local' -or $rule.Name -notlike 'TCP Query User{*}*' -or
                            [int]$rule.Profile -ne 6 -or $port.Protocol -ne 'TCP' -or $profile.DefaultInboundAction -ne 'Block'){exit 14}
                        $blocks+=$rule.Name
                        continue
                    }
                    if($port.LocalPort -notcontains 'Any' -and $port.LocalPort -notcontains '58439'){continue}
                    $addr=$rule|Get-NetFirewallAddressFilter
                    if((Covers $addr.LocalAddress $ip 32) -and (Covers $addr.RemoteAddress '{{{parts[0]}}}' {{{prefix}}})){$allowed=$true}
                }
            }
            if($blocks.Count -and !$replace){exit 15}
            if(!$install){if($allowed){exit 11};exit 10}
            if(!$allowed){
                $name='VibeCoder.Devices.'+[guid]::NewGuid().ToString('N')
                New-NetFirewallRule -Name $name -DisplayName ('VibeCoder.Server - TCP 58439 - '+$subnet) -Program $exe -Profile Private -Direction Inbound -Action Allow -Protocol TCP -LocalPort 58439 -LocalAddress $ip -RemoteAddress $subnet -EdgeTraversalPolicy Block | Out-Null
            }
            foreach($block in $blocks){Set-NetFirewallRule -Name $block -Profile Public}
            exit 11
            """;
        var code=await Execute(script,install);
        return Enum.IsDefined(typeof(Result),code)?(Result)code:Result.Failed;
    }
}
