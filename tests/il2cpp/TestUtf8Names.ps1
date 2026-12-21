#requires -Version 5.1
# Compile the production import, but invoke only the CRT byte comparator.
# No game assemblies are referenced or loaded.
param([string]$Members = '')
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$out = Join-Path $repo 'artifacts\il2cpp-utf8-names'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$result = Join-Path $out $(if ($Members) { 'metadata.txt' } else { 'result.txt' })
Set-Content -LiteralPath $result -Value 'UTF-8 import verification pending' -Encoding ASCII
$src = Join-Path $repo 'src\Il2Cpp\Native.cs'
$code = Get-Content -LiteralPath $src -Raw -Encoding UTF8
$decl = [regex]::Match($code, 'extern P il2cpp_class_get_field_from_name\(P klass,\s*(?<name>[^;]+?)\);')
if (!$decl.Success) { throw 'Missing native field lookup import' }
$fixture = @'
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using DnoCoop.Il2Cpp;

internal static class TestUtf8Names
{
    // Reuse the exact string parameter declaration from the game import.
    [DllImport("msvcrt.dll", EntryPoint = "strcmp", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    static extern int Compare(byte[] expected, __NAME_PARAMETER__);

    static int checks;
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
        ++checks;
    }
    static byte[] Terminated(string text)
    {
        return new UTF8Encoding(false, true).GetBytes(text + "\0");
    }
    static void Main(string[] args)
    {
        const string symbol = "il2cpp_class_get_field_from_name";
        const string field = "\u0441ommonConfiguration";
        var method = typeof(Native).GetMethod(symbol, BindingFlags.NonPublic | BindingFlags.Static);
        var import = method.GetCustomAttribute<DllImportAttribute>();
        var parameter = method.GetParameters()[1];
        var format = parameter.GetCustomAttribute<MarshalAsAttribute>();
        Check(import.Value == "GameAssembly.dll" && import.EntryPoint == symbol &&
            method.ReturnType == typeof(IntPtr) && method.GetParameters()[0].ParameterType == typeof(IntPtr),
            "unchanged native export and pointer signature");
        Check(parameter.ParameterType == typeof(string) && format != null && format.Value == UnmanagedType.LPUTF8Str,
            "production import explicitly uses UTF-8");
        var expected = new byte[] { 0xd1, 0x81 }.Concat(Terminated("ommonConfiguration")).ToArray();
        Check(Compare(expected, field) == 0, "U+0441 reaches native code as D1 81 with a final NUL");
        Check(Compare(expected, "commonConfiguration") != 0 && Compare(expected, "?ommonConfiguration") != 0,
            "Latin c and lossy replacement are distinct");
        Check(Compare(Terminated("_currentSettings"), "_currentSettings") == 0, "ASCII fields unchanged");
        Check(Compare(Terminated("\u5730\u56fe\U0001f309"), "\u5730\u56fe\U0001f309") == 0,
            "three- and four-byte sequences");
        if (args.Length == 1)
        {
            const string owner = "Components.SingletonComponents.DefaultSettingsSingletonManagedWrapper";
            const string type = "ScriptableObjectDefinitions.CommonConfigurationDefinition";
            string prefix = "DNO.Main\t" + owner + "\tfield\t";
            var candidates = File.ReadLines(args[0], new UTF8Encoding(false, true))
                .Where(s => s.StartsWith(prefix, StringComparison.Ordinal))
                .Select(s => s.Split('\t')).Where(s => s.Length == 7 && s[5] == type).ToArray();
            Check(candidates.Length == 1 && candidates[0][3] == field && Compare(expected, candidates[0][3]) == 0,
                "v112 metadata exact field name and type");
        }
        Console.WriteLine("Checks passed " + checks);
    }
}
'@
$test = Join-Path $out 'TestUtf8Names.cs'
$fixture.Replace('__NAME_PARAMETER__', $decl.Groups['name'].Value) | Set-Content -LiteralPath $test -Encoding UTF8
$program = Join-Path $out 'TestUtf8Names.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /langversion:5 /unsafe /platform:x64 /codepage:65001 ('/out:' + $program) $src $test
if ($LASTEXITCODE) { throw 'UTF-8 import test compilation failed' }
$testArgs = @()
if ($Members) { $testArgs += (Resolve-Path -LiteralPath $Members).Path }
$lines = & $program @testArgs
$code = $LASTEXITCODE
$lines
if ($code -ne 0 -or !($lines -match '^Checks passed [1-9][0-9]*$')) { throw "UTF-8 import test failed with code $code" }
$lines | Set-Content -LiteralPath $result -Encoding UTF8
