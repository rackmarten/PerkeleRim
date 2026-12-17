# Pester 5 tests for Enter-BuildPriority and Exit-BuildPriority (scripts/common.ps1), run by scripts/test.ps1.

BeforeAll {
    . (Join-Path $PSScriptRoot '..\common.ps1')
    $self = Get-Process -Id $PID
    $original = $self.PriorityClass  # test.ps1 itself runs these at BelowNormal
    $exe = Join-Path $PSHOME $(if ($PSVersionTable.PSEdition -eq 'Core') { 'pwsh.exe' } else { 'powershell.exe' })
}

AfterAll {
    (Get-Process -Id $PID).PriorityClass = $original
}

Describe 'Enter-BuildPriority' {
    BeforeEach { (Get-Process -Id $PID).PriorityClass = 'Normal' }

    It 'lowers a normal process to below normal and returns what it was' {
        $before = Enter-BuildPriority
        $before | Should -Be 'Normal'
        (Get-Process -Id $PID).PriorityClass | Should -Be 'BelowNormal'
    }
    It 'hands below normal down to what it starts (a compiler)' {
        $before = Enter-BuildPriority
        try { $child = & $exe -NoProfile -Command '(Get-Process -Id $PID).PriorityClass.ToString()' }
        finally { Exit-BuildPriority $before }
        $child | Should -Be 'BelowNormal'
    }
    It 'leaves a process already lower alone' {
        (Get-Process -Id $PID).PriorityClass = 'Idle'
        $before = Enter-BuildPriority
        $before | Should -Be 'Idle'
        (Get-Process -Id $PID).PriorityClass | Should -Be 'Idle'
    }
}

Describe 'Exit-BuildPriority' {
    It 'puts back the class Enter-BuildPriority found' {
        (Get-Process -Id $PID).PriorityClass = 'Normal'
        Exit-BuildPriority (Enter-BuildPriority)
        (Get-Process -Id $PID).PriorityClass | Should -Be 'Normal'
    }
}
