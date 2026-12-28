param([string]$BaseUrl = 'http://127.0.0.1:18080')
$ErrorActionPreference = 'Stop'
$endpoint = "$BaseUrl/api/Password/GetPassword"
$template = 'Test&+#{random:24}'
$url = $endpoint + '?template=' + [uri]::EscapeDataString($template)
$previous = $null
foreach ($attempt in 1..2) {
    $response = Invoke-WebRequest -UseBasicParsing -Uri $url -MaximumRedirection 0
    $data = $response.Content | ConvertFrom-Json
    $keys = $data.PSObject.Properties.Name
    if ($keys -cnotcontains 'TemplateText' -or $keys -cnotcontains 'GeneratedPassword' -or
        $data.TemplateText -cne $template -or $data.GeneratedPassword -cnotmatch '^Test&\+#.{24}$' -or
        $previous -ceq $data.GeneratedPassword -or $response.Headers['Cache-Control'] -notmatch 'no-store') {
        throw 'Check the API field names, template encoding, password length, and cache settings.'
    }
    $previous = $data.GeneratedPassword
}
foreach ($bad in @('', '{random:4097}', 'number{4:8-2}', '{special:999999999999}', '{random{upper:6}:5}')) {
    try {
        $null = Invoke-WebRequest -UseBasicParsing -Uri ($endpoint + '?template=' + [uri]::EscapeDataString($bad))
    } catch {
        if ([int]$_.Exception.Response.StatusCode -eq 400) { continue }
        throw
    }
    throw "Expected HTTP 400 for template '$bad'."
}
Write-Output 'Passed GET, JSON field names, encoding, length, freshness, cache headers, and five validation checks.'
