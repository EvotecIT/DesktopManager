BeforeAll {
    . "$PSScriptRoot/TestBootstrap.ps1"
}

Describe 'Register-DesktopRadioEvent' {
    It 'disposes the radio watcher when the subscription is removed' -Skip:($env:OS -ne 'Windows_NT') {
        $subscriber = Register-DesktopRadioEvent -ErrorAction Stop | Select-Object -First 1
        $service = $subscriber.SourceObject

        try {
            Unregister-Event -SubscriptionId $subscriber.SubscriptionId -Force -ErrorAction Stop

            $failure = $null
            try {
                $null = $service.GetRadiosAsync([System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
            } catch {
                $failure = $_.Exception.InnerException
            }
            $failure | Should -BeOfType ([System.ObjectDisposedException])
        } finally {
            Unregister-Event -SubscriptionId $subscriber.SubscriptionId -Force -ErrorAction SilentlyContinue
            $service.Dispose()
        }
    }
}
