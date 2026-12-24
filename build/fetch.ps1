$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Force pkg | Out-Null
$packages=Get-Content locked.json -Raw | ConvertFrom-Json
$packages | ForEach-Object -Parallel {
 $ErrorActionPreference='Stop'
 $p = $_
 if ($p.file -notmatch '^mingw-w64-ucrt-x86_64-[a-zA-Z0-9+._~-]+\.pkg\.tar\.zst$' -or $p.sha -notmatch '^[a-f0-9]{64}$') {
   throw 'Invalid package entry'
 }
 $dest = "pkg/"+$p.file
 if (!(Test-Path $dest) -or ((Get-FileHash $dest).Hash -ne $p.sha)) {
   curl.exe --retry 2 --max-time 150 -fsSL ("https://repo.msys2.org/mingw/ucrt64/"+$p.file) -o $dest
   if($LASTEXITCODE -ne 0 -or (Get-FileHash $dest).Hash -ne $p.sha) { throw "Failed $($p.name)" }
 }
 if (!(Test-Path ($dest+'.ok')) -or (Get-Content ($dest+'.ok') -Raw).Trim() -ne $p.sha) {
   tar.exe -xf $dest ucrt64
   if ($LASTEXITCODE -ne 0) { throw "Extract failed $($p.name)" }
   Set-Content ($dest+'.ok') $p.sha
 }
} -ThrottleLimit 6
foreach ($p in $packages) {
    $marker = "pkg/$($p.file).ok"
    if (!(Test-Path $marker) -or (Get-Content $marker -Raw).Trim() -ne $p.sha) {
        throw "Missing or incomplete package: $($p.name)"
    }
}
