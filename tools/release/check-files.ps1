# Fails when something that is about to be shipped holds what it must not: a path or name of this PC,
# and with -Tidy also development files and empty folders. release.ps1 runs it on every file of a release.
param(
    [Parameter(Mandatory)][string]$Folder,
    # paths and names of this PC; looked for without case, as whole words, as UTF-8 and UTF-16
    [string[]]$Secrets = @(),
    # for what a player unpacks
    [switch]$Tidy
)
$ErrorActionPreference = 'Stop'
if (-not ('ShippedText' -as [type])) {
    Add-Type -TypeDefinition @'
using System.Collections.Generic;
using System.IO;
using System.Text;

public static class ShippedText
{
    public static string[] Find(string file, string[] words)
    {
        byte[] data = File.ReadAllBytes(file);
        var patterns = new List<byte[]>();
        var names = new List<string>();
        var widths = new List<int>();
        foreach (string word in words)
        {
            patterns.Add(Encoding.UTF8.GetBytes(word.ToLowerInvariant())); names.Add(word); widths.Add(1);
            patterns.Add(Encoding.Unicode.GetBytes(word.ToLowerInvariant())); names.Add(word); widths.Add(2);
        }

        var starts = new List<int>[256];
        for (int p = 0; p < patterns.Count; p++)
        {
            int first = patterns[p][0];
            if (starts[first] == null) starts[first] = new List<int>();
            starts[first].Add(p);
        }

        var found = new List<string>();
        for (int i = 0; i < data.Length; i++)
        {
            List<int> candidates = starts[Lower(data[i])];
            if (candidates == null) continue;
            foreach (int p in candidates)
            {
                byte[] pattern = patterns[p];
                if (i + pattern.Length > data.Length) continue;
                int j = 1;
                while (j < pattern.Length && Lower(data[i + j]) == pattern[j]) j++;
                if (j == pattern.Length && !IsWord(data, i - widths[p]) && !IsWord(data, i + pattern.Length)
                    && !found.Contains(names[p]))
                {
                    found.Add(names[p]);
                }
            }
        }

        return found.ToArray();
    }

    private static byte Lower(byte b) { return b >= 'A' && b <= 'Z' ? (byte)(b + 32) : b; }

    private static bool IsWord(byte[] data, int i) { return i >= 0 && i < data.Length && char.IsLetterOrDigit((char)data[i]); }
}
'@
}

$problems = @()
$full = (Resolve-Path $Folder).Path.TrimEnd('\')
$files = @(Get-ChildItem $full -Recurse -File -Force)
foreach ($file in $files) {
    $relative = $file.FullName.Substring($full.Length + 1)
    if ($Tidy -and ($relative -match '\.(pdb|xml|map|log|ps1|psm1|mjs|cs|csproj|sln|slnx|md|bak|tmp|orig|rej|yml|yaml)$' -or
            $relative -match '(^|\\)(mock|tests?|node_modules|runtimes)\\' -or
            $relative -match '(^|\\)mock[-.]|\.(test|spec)\.|(^|\\)\.git')) {
        $problems += "development file: $relative"
    }
    if ($Secrets) {
        foreach ($secret in [ShippedText]::Find($file.FullName, $Secrets)) { $problems += "$relative holds '$secret'" }
    }
}
if ($Tidy) {
    foreach ($directory in Get-ChildItem $full -Recurse -Directory -Force) {
        if (-not (Get-ChildItem $directory.FullName -Force)) { $problems += "empty folder: $($directory.FullName.Substring($full.Length + 1))" }
    }
}
if ($problems) { throw "Not fit to ship ($full):`n  " + ($problems -join "`n  ") }
Write-Host "Checked $($files.Count) files in $full"
