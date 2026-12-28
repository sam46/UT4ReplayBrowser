$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'UT4ReplayBrowser.exe'))
Add-Type -AssemblyName System.Windows.Forms
[Windows.Forms.Application]::SetUnhandledExceptionMode([Windows.Forms.UnhandledExceptionMode]::ThrowException)
[Windows.Forms.Application]::EnableVisualStyles()
$clock = [Diagnostics.Stopwatch]::StartNew()
$cache=Join-Path $PSScriptRoot 'replay-list.cache.json'
if ((Test-Path -LiteralPath $cache) -and ($env:UT4_TEST_RENDER -eq '1' -or $env:UT4_TEST_CACHE -eq '1')) {
    $json=[IO.File]::ReadAllText($cache)
} else {
    $demoRows=foreach($i in 1..200) {
        @{app='UnrealTournament';changelist=3525360;sessionName=$i.ToString('x32');friendlyName="DM-Test $i";demoTimeInMs=30000;timestamp='2026-01-01T08:00:00Z';bIsLive=($i % 10 -eq 0)}
    }
    $json=@{replays=$demoRows}|ConvertTo-Json -Depth 4
}
$rows = [Replay]::Parse($json)
if ($rows.Count -lt 1) {throw 'No results'}
foreach ($row in $rows) {
    if ($row.Command() -cnotmatch '^demoplay [a-fA-F0-9]{32}$') {throw 'Unsafe command'}
}
"Verified $($rows.Count) replay commands in $($clock.ElapsedMilliseconds) ms"
$invalid = $json.Replace($rows[0].sessionName, 'bad|quit')
if ([Replay]::Parse($invalid).Count -ne ($rows.Count - 1)) {throw 'Expected malformed ID rejection'}
$bad = $json.Replace($rows[0].sessionName, $rows[1].sessionName)
if ([Replay]::Parse($bad).Count -ne ($rows.Count - 1)) {throw 'Duplicate ID accepted'}
$ui = New-Object Browser
$testStars=Join-Path ([IO.Path]::GetTempPath()) ('ut4-favorites-'+[Guid]::NewGuid().ToString('N')+'.json')
try {
    $flags = [Reflection.BindingFlags]'Instance, NonPublic'
    $type = $ui.GetType()
    $type.GetField('resume',$flags).SetValue($ui,$false)
    $type.GetField('offlineTest',$flags).SetValue($ui,$true)
    $tabs=$type.GetField('tabs',$flags).GetValue($ui)
    $check=$type.GetField('checkUpdates',$flags).GetValue($ui)
    $install=$type.GetField('installUpdate',$flags).GetValue($ui)
    $pluginButton=$type.GetField('installPlugin',$flags).GetValue($ui)
    $pluginState=$type.GetField('sourcePlugin',$flags)
    $pluginHeader=$type.GetField('headerPlugin',$flags).GetValue($ui)
    $header=$type.GetField('headerBar',$flags).GetValue($ui)
    $syncPlugin=$type.GetMethod('ShowPluginState',$flags)
    $detected=$pluginState.GetValue($ui)
    if (!$tabs.TabPages[3].Contains($pluginButton) -or $pluginButton.Enabled -eq $pluginState.GetValue($ui)) {
        throw 'Incorrect plugin action on the Updates page'
    }
    $pluginState.SetValue($ui,$false)
    $syncPlugin.Invoke($ui,[object[]]@($null))
    if($pluginHeader.Parent -ne $header -or !$pluginHeader.Enabled -or
       $pluginHeader.Text -notmatch 'Install ReplaySource' -or $tabs.SelectedIndex -ne 0 -or
       [Math]::Abs($pluginHeader.Left+$pluginHeader.Width/2-$header.Width/2) -gt 1) {
        throw 'ReplaySource must be offered in the center of the header on launch'
    }
    if (!$assembly.GetManifestResourceNames().Contains('ReplaySource.dll') -or
        !$assembly.GetManifestResourceNames().Contains('ReplaySource.uplugin')) {throw 'Plugin resources missing'}
    if ($tabs.TabCount -ne 4 -or $tabs.TabPages[3].Text -ne 'Updates' -or !$check.Enabled -or $install.Enabled) {
        throw 'Unexpected initial update controls'
    }
    $offer=$type.GetField('headerUpdate',$flags).GetValue($ui)
    $release=$type.GetField('availableRelease',$flags)
    $syncUpdates=$type.GetMethod('UpdateReleaseButtons',$flags)
    $parseRelease=$assembly.GetType('AppRelease').GetMethod('Parse',[Reflection.BindingFlags]'Static, NonPublic')
    $metadata=@{tag_name='v99.12.0';assets=@(@{name='UT4ReplayBrowser.exe';size=42;digest=('sha256:'+('a'*64))})}|ConvertTo-Json -Depth 4
    $release.SetValue($ui,$parseRelease.Invoke($null,[object[]]@([string]$metadata)))
    $syncUpdates.Invoke($ui,$null)
    if (!$offer.Enabled -or !$install.Enabled -or $offer.Text -notmatch '99\.12\.0' -or
        $offer.Parent -ne $type.GetField('headerBar',$flags).GetValue($ui) -or $tabs.SelectedIndex -ne 0) {
        throw 'A newer version should appear in the header without switching tabs'
    }
    $originalSize=$ui.Size
    $ui.Size=$ui.MinimumSize
    $backupState=$type.GetField('serviceState',$flags).GetValue($ui)
    foreach($installed in @($false,$true)) {
        $pluginState.SetValue($ui,$installed)
        $syncPlugin.Invoke($ui,[object[]]@($null))
        if($offer.Right -ge $pluginHeader.Left -or $pluginHeader.Right -ge $backupState.Left -or
           $backupState.Width -lt 80 -or $pluginButton.Enabled -eq $installed) {
            throw 'Header actions overlap at minimum size or plugin buttons disagree'
        }
    }
    if ($pluginHeader.Text -notmatch 'ReplaySource installed') {throw 'Missing installed status in header'}
    $ui.Size=$originalSize
    $pluginState.SetValue($ui,$detected)
    $syncPlugin.Invoke($ui,[object[]]@($null))
    'Verified ReplaySource action and installed status alongside the update offer.'
    $release.SetValue($ui,$parseRelease.Invoke($null,[object[]]@('{"tag_name":"v1.0.0"}')))
    $syncUpdates.Invoke($ui,$null)
    if ($offer.Enabled -or $install.Enabled -or $offer.Text) {throw 'Offered a downgrade'}
    $release.SetValue($ui,$null)
    'Verified global update offer and downgrade suppression.'
    $tabs.SelectedIndex=3
    $tabs.SelectedIndex=0
    $nav=$type.GetField('nav',$flags).GetValue($ui)
    if ($nav.Count -ne $tabs.TabCount) {throw 'Missing navigation buttons'}
    $navigationState=$nav[0].GetType().GetField('Active',$flags)
    foreach($page in 1,2,3,0) {
        $tabs.SelectedIndex=$page
        for($i=0;$i -lt $nav.Count;$i++) {
            if($navigationState.GetValue($nav[$i]) -ne ($page -eq $i)) {throw 'Incorrect highlighted page'}
        }
    }
    if ($type.GetField('clearRule',$flags).GetValue($ui).Visible) {throw 'Unexpected rule shortcut'}
    $appData=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'UT4ReplayBrowser'
    if ($type.GetField('settings',$flags).GetValue($ui) -ne (Join-Path $appData 'replay-list.cache.archive-settings')) {
        throw 'Preferences must use per-user application data'
    }
    $store=$assembly.GetType('Favorites').GetConstructor($flags,$null,[type[]]@([string]),$null).Invoke([object[]]@([string]$testStars))
    $type.GetField('favorites',$flags).SetValue($ui,$store)
    $type.GetField('rows',$flags).SetValue($ui,$rows)
    $render = $type.GetMethod('RenderRows',$flags)
    $render.Invoke($ui,$null)
    $filter = $type.GetField('filter',$flags).GetValue($ui)
    $list = $type.GetField('list',$flags).GetValue($ui)
    $search = $type.GetField('search',$flags).GetValue($ui)
    $countDone = $list.Items.Count
    $filter.SelectedIndex = 1
    $countLive = $list.Items.Count
    $filter.SelectedIndex = 2
    if ($countDone + $countLive -ne $rows.Count -or $list.Items.Count -ne $rows.Count) {throw 'Status filters failed'}
    $search.Text = $rows[0].sessionName
    if ($list.Items.Count -ne 1) {throw 'ID filter failed'}
    $search.Text = $rows[0].friendlyName
    if ($list.Items.Count -lt 1) {throw 'Name filter failed'}
    $search.Text = ''
    $filter.SelectedIndex = 0
    "Passed search, invalid IDs, duplicates and status filters, $countDone finished and $countLive live"
    if($countDone -ge 2) {
        $null=$list.Handle
        $publicButton=$type.GetField('publicMatches',$flags).GetValue($ui)
        $savedButton=$type.GetField('saved',$flags).GetValue($ui)
        $favoritesButton=$type.GetField('favoritesButton',$flags).GetValue($ui)
        if(!$publicButton.Checked -or $savedButton.Checked -or $favoritesButton.Checked) {throw 'Public view must start selected'}
        $entry=$list.Items[1]
        $entry.Selected=$true
        $star=$type.GetMethod('ToggleFavorite',$flags)
        $view=$type.GetMethod('ToggleFavorites',$flags)
        $selected=$entry.Tag
        $star.Invoke($ui,[object[]]@($selected))
        if ($entry.SubItems[7].Text -ne [string][char]0x2605) {throw 'Favorite row marker missing'}
        $search.Text=$selected.sessionName
        $view.Invoke($ui,$null)
        if(!$favoritesButton.Checked -or $savedButton.Checked -or $publicButton.Checked) {throw 'Incorrect favorites indicator'}
        if($list.Items.Count -ne 1 -or $list.Items[0].Name -ne $selected.sessionName) {throw 'Favorites list incorrect'}
        $list.Items[0].Selected=$true
        $star.Invoke($ui,[object[]]@($selected))
        if($list.Items.Count -ne 0){throw 'Removed favorite still visible'}
        $view.Invoke($ui,$null)
        $title=$type.GetField('matchTitle',$flags).GetValue($ui)
        if($search.Text -ne $selected.sessionName -or $list.SelectedItems.Count -ne 1 -or $title.Text -ne $selected.friendlyName) {
            throw 'Favorites did not restore filter, selection and details'
        }
        $search.Clear()
        'Verified star toggle, favorites view, removal and restored search and match details.'
        $filter.SelectedIndex=2
        $search.Text=$selected.sessionName
        $pluginField=$type.GetField('sourcePlugin',$flags)
        $hasPlugin=$pluginField.GetValue($ui)
        $pluginField.SetValue($ui,$true)
        $type.GetMethod('ReadArchive',$flags).Invoke($ui,$null)
        if(!$savedButton.Checked -or $publicButton.Checked -or $favoritesButton.Checked -or $search.Text -or
            $list.Columns[6].Text -ne 'Cloud' -or $list.Items.Count) {throw 'Saved view state incorrect'}
        $copyAction=$type.GetField('copy',$flags).GetValue($ui)
        $localCommand=$type.GetMethod('UseSourceCommand',$flags)
        if ($copyAction.Text -ne 'Copy play command' -or !$localCommand.Invoke($ui,[object[]]@($selected))) {
            throw 'Saved matches with ReplaySource must offer a local command'
        }
        $pluginField.SetValue($ui,$false)
        $type.GetMethod('UpdateBackupAction',$flags).Invoke($ui,$null)
        $type.GetMethod('AvailabilityActions',$flags).Invoke($ui,$null)
        if ($copyAction.Text -ne 'Open match folder' -or $localCommand.Invoke($ui,[object[]]@($selected))) {
            throw 'Missing fallback for a game without ReplaySource'
        }
        $pluginField.SetValue($ui,$true)
        $search.Text='local search'
        $switch=$type.GetMethod('SwitchView',$flags)
        $viewType=$switch.GetParameters()[0].ParameterType
        $switch.Invoke($ui,[object[]]@([Enum]::Parse($viewType,'Public'),$null))
        if ($localCommand.Invoke($ui,[object[]]@($selected)) -or $copyAction.Text -ne 'Copy play command') {
            throw 'Public matches must keep the regular demoplay command'
        }
        $pluginField.SetValue($ui,$hasPlugin)
        if(!$publicButton.Checked -or $savedButton.Checked -or $filter.SelectedIndex -ne 2 -or
            $list.Columns[6].Text -ne 'On disk' -or $search.Text -ne $selected.sessionName -or
            $list.SelectedItems.Count -ne 1 -or $title.Text -ne $selected.friendlyName) {throw 'Public list state was lost'}
        $type.GetMethod('ReadArchive',$flags).Invoke($ui,$null)
        if($search.Text -ne 'local search'){throw 'Saved search was lost'}
        $search.Clear()
        $switch.Invoke($ui,[object[]]@([Enum]::Parse($viewType,'Public'),$null))
        $search.Clear();$filter.SelectedIndex=0
        'Verified active list indicators, independent filters and offline switching.'
    }
    if ($env:UT4_TEST_LIBRARY -eq '1') {
        $testArchive=$type.GetField('archive',$flags).GetValue($ui)
        if($env:UT4_TEST_ARCHIVE -and $testArchive -ne $env:UT4_TEST_ARCHIVE){throw 'Unexpected test archive'}
        $ui.ShowInTaskbar=$false
        $ui.Opacity=0
        $ui.Show()
        [Windows.Forms.Application]::DoEvents()
        $ui.Hide()
        $local=$type.GetField('localDetails',$flags).GetValue($ui)
        $timeout=[Diagnostics.Stopwatch]::StartNew()
        while ($local.Count -eq 0 -and $timeout.Elapsed.TotalSeconds -lt 30) {
            [Windows.Forms.Application]::DoEvents()
            Start-Sleep -Milliseconds 30
        }
        $match=$local.Values | Where-Object {$_.Players.Count -gt 0 -and $_.Host} | Select-Object -First 1
        if (!$match) {throw 'No known player and host found while hidden'}
        $ui.Show()
        $type.GetField('saved',$flags).GetValue($ui).PerformClick()
        $list.Items[0].Selected=$true
        [Windows.Forms.Application]::DoEvents()
        $play=$type.GetField('saveMatch',$flags).GetValue($ui)
        if (!$play.Enabled -or $play.Text -ne 'Play locally') {throw 'Missing local playback action'}
        $savedID=$list.SelectedItems[0].Name
        $type.GetField('publicMatches',$flags).GetValue($ui).PerformClick()
        if ($list.Columns[6].Text -ne 'On disk') {throw 'Public view click failed'}
        $type.GetField('saved',$flags).GetValue($ui).PerformClick()
        if ($list.SelectedItems.Count -ne 1 -or $list.SelectedItems[0].Name -ne $savedID -or
            $play.Text -ne 'Play locally') {throw 'Saved selection was not restored'}
        $picker=$type.GetField('playerFilter',$flags).GetValue($ui)
        $picker.SelectedItem=$match.Players[0]
        $search.Text=$match.Players[0]+' '+$match.Host
        if ($picker.SelectedIndex -lt 1 -or $list.Items.Count -lt 1) {throw 'Combined offline search failed'}
        $search.Text='NoSuchMatch_UT4_Test_82'
        if ($list.Items.Count) {throw 'Unexpected search result'}
        $tabs=$type.GetField('tabs',$flags).GetValue($ui)
        $tabs.SelectedIndex=2
        [Windows.Forms.Application]::DoEvents()
        $players=$type.GetField('playerNames',$flags).GetValue($ui)
        $servers=$type.GetField('serverNames',$flags).GetValue($ui)
        $players.Reset([string[]]@($match.Players[0]))
        $servers.Reset([string[]]@($match.Host))
        $logic=$type.GetField('logic',$flags).GetValue($ui)
        $logic.SelectedIndex=1
        $preview=$type.GetField('preview',$flags).GetValue($ui)
        if (!@($preview.Items | Where-Object {$_.Text -eq 'Keep'}).Count) {throw 'Missing retention preview'}
        $type.GetMethod('SearchWithRule',$flags).Invoke($ui,@($true))
        if ($tabs.SelectedIndex -ne 0 -or $list.Items.Count -lt 1) {throw 'Reusing a rule for search failed'}
        $button=$type.GetField('clearRule',$flags).GetValue($ui)
        $button.PerformClick()
        if ($type.GetField('searchRule',$flags).GetValue($ui)) {throw 'Search rule stayed active'}
        "Verified hidden indexing of $($local.Count) matches, view switching, offline search, retention preview and rule reuse."
    }
    if ($env:UT4_TEST_RENDER -eq '1') {
        $ui.ShowInTaskbar = $false
        $ui.Opacity = 0
        $ui.Show()
        [Windows.Forms.Application]::DoEvents()
        $recent = $type.GetField('recent',$flags).GetValue($ui)
        if ($recent.Enabled) { $recent.PerformClick() }
        $timeout = [Diagnostics.Stopwatch]::StartNew()
        while (!$recent.Enabled -and $timeout.Elapsed.TotalSeconds -lt 30) {
            [Windows.Forms.Application]::DoEvents()
            Start-Sleep -Milliseconds 40
        }
        $status = $type.GetField('status',$flags).GetValue($ui).Text
        Write-Output $status
        if ($status -notlike '*matches received*') {throw 'Public refresh failed'}
        $detailMap=$type.GetField('details',$flags).GetValue($ui)
        $candidate=$list.Items | Where-Object { $detailMap.ContainsKey($_.Name) -and $detailMap[$_.Name].Players.Count -gt 1 } | Select-Object -First 1
        if ($candidate) {
            $match=$detailMap[$candidate.Name]
            $search.Text=$match.Players[0]
            if(!$list.Items.ContainsKey($candidate.Name)) {throw 'Player search missed a matching replay'}
            $search.Clear()
            $hosts=$type.GetField('hostFilter',$flags).GetValue($ui)
            $hosts.SelectedItem=$match.Host
            if(!$list.Items.Count -or @($list.Items|Where-Object {$_.SubItems[2].Text -ne $match.Host}).Count) { throw 'Server filter failed' }
            $hosts.SelectedIndex=0
            $list.Items[$candidate.Name].Selected=$true
            $people=$type.GetField('people',$flags).GetValue($ui)
            if($people.Items.Count -ne ($match.Players.Count+$match.Bots.Count)){throw 'Selected roster missing'}
            for($i=0;$i -lt $people.Items.Count;$i++){$people.Items[$i]='Player '+($i+1)}
            'Verified indexed player search, server filter and roster display'
        } else { $list.Items[0].Selected = $true }
        if (!$type.GetField('copy',$flags).GetValue($ui).Enabled) { throw 'Copy button inactive' }
        $bitmap = New-Object Drawing.Bitmap($ui.Width, $ui.Height)
        $ui.DrawToBitmap($bitmap,(New-Object Drawing.Rectangle(0,0,$ui.Width,$ui.Height)))
        $bitmap.Save((Join-Path $PSScriptRoot 'replay-ui-test.png'),[Drawing.Imaging.ImageFormat]::Png)
        $tabs=$type.GetField('tabs',$flags).GetValue($ui)
        $tray=$type.GetField('tray',$flags).GetValue($ui)
        if (!$tray.Visible -or $tray.Text -notmatch 'off' -or $tabs.TabPages[1].Text -ne 'Backup') {throw 'Tray or Backup tab missing'}
        $tabs.SelectedIndex=1
        [Windows.Forms.Application]::DoEvents()
        $ui.DrawToBitmap($bitmap,(New-Object Drawing.Rectangle(0,0,$ui.Width,$ui.Height)))
        $bitmap.Save((Join-Path $PSScriptRoot 'backup-ui-test.png'),[Drawing.Imaging.ImageFormat]::Png)
        $state = $type.GetMethod('State',$flags)
        $icons = foreach ($n in 0,1,2,3) {
            $state.Invoke($ui,@($n,'Test status'))
            $tray.Icon.Handle.ToInt64()
        }
        if (@($icons|Sort-Object -Unique).Count -ne 4) { throw 'Expected different tray icons' }
        $type.GetField('hide',$flags).GetValue($ui).PerformClick()
        if($ui.Visible -or !$tray.Visible){throw 'Hide to tray failed'}
        $type.GetMethod('RestoreWindow',$flags).Invoke($ui,$null)
        if(!$ui.Visible -or !$tray.Visible){throw 'Restore from tray failed'}
        'Verified Replays and Backup, four tray icons, hide and restore'
        $bitmap.Dispose()
    }
} finally {
    $ui.Dispose()
    if(Test-Path -LiteralPath $testStars){[IO.File]::Delete($testStars)}
}
