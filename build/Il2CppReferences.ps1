# Pass /noconfig /nostdlib to csc for the IL2CPP target only. Use the
# CoreCLR runtime already locked in vendor-lock.json, including its facades
# for calls into existing netstandard2.0 and mscorlib-based dependencies.
function Get-Il2CppReferences {
    $runtime = Join-Path (Split-Path $PSScriptRoot -Parent) 'vendor\dotnet-8.0.28-win-x64'
    foreach ($name in @(
        'mscorlib', 'netstandard', 'System.Private.CoreLib', 'System.Runtime',
        'System.Runtime.InteropServices', 'System.Collections', 'System.Linq',
        'System.Memory', 'System.Text.Json', 'System.Text.RegularExpressions',
        'System.Threading', 'System.Console', 'System.Security.Cryptography',
        'System.ComponentModel.Primitives', 'System.Diagnostics.Process',
        'System.Net.Primitives', 'System.Net.Sockets', 'System.Net.NetworkInformation'
    )) {
        $file = Join-Path $runtime ($name + '.dll')
        (Resolve-Path -LiteralPath $file -ErrorAction Stop).Path
    }
}
