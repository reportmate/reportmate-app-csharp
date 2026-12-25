<#
.SYNOPSIS
    Writes the API types in src/Api/Generated from openapi/openapi.json, the spec
    of the API commit named in openapi/api-commit.

.PARAMETER Check
    Fail if the committed file differs from what the spec generates.
#>
param([switch]$Check)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)

$target = 'src/Api/Generated/ApiTypes.g.cs'
$work = Join-Path ([IO.Path]::GetTempPath()) "reportmate-api-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # The spec writes a nullable field as anyOf of its type and "null", which the
    # generator reads as an untyped object. Such a field is never required, so the
    # type alone generates the same optional property.
    $filter = 'walk(if type == "object" and (.anyOf | type) == "array" and (.anyOf | length) == 2 and any(.anyOf[]; . == {"type": "null"}) then del(.anyOf) + (.anyOf[] | select(. != {"type": "null"})) else . end)'
    $program = Join-Path $work 'nullable.jq'
    $spec = Join-Path $work 'openapi.json'
    Set-Content $program $filter
    jq -f $program openapi/openapi.json | Set-Content $spec
    if ($LASTEXITCODE -ne 0) { throw 'jq failed' }

    $out = Join-Path $work 'ApiTypes.g.cs'
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed' }
    dotnet nswag openapi2csclient "/input:$spec" "/output:$out" /namespace:ReportMate.Api /className:ReportMateApi `
        /generateClientClasses:false /generateClientInterfaces:false /generateExceptionClasses:false `
        /jsonLibrary:SystemTextJson /generateNullableReferenceTypes:true /generateOptionalPropertiesAsNullable:true
    if ($LASTEXITCODE -ne 0) { throw 'nswag failed' }

    $text = (Get-Content $out -Raw).Replace("`r`n", "`n")
    if ($Check) {
        if ($text -cne (Get-Content $target -Raw).Replace("`r`n", "`n")) {
            throw "$target is out of date: run scripts/generate-api-types.ps1"
        }
    }
    else {
        Set-Content $target $text -NoNewline
    }
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
