param([string]$Script, [string]$Out)
$tokens = $null; $errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($Script, [ref]$tokens, [ref]$errors)
if ($errors.Count -gt 0) { $errors | ForEach-Object { Write-Host $_ }; exit 1 }
$assign = $ast.Find({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -eq '$source' }, $true)
[IO.File]::WriteAllText($Out, $assign.Right.Expression.Value)
