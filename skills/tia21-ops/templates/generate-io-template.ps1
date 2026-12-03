param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'IO点表标准模板.xlsx')
)

$ErrorActionPreference = "Stop"

$excel = New-Object -ComObject Excel.Application
$excel.Visible = $false
$excel.DisplayAlerts = $false

try {
    $wb = $excel.Workbooks.Add()

    # ===== Sheet1「IO点表」=====
    $ws1 = $wb.Worksheets.Item(1)
    $ws1.Name = "IO点表"

    # 标题行（合并 A1:H1）
    $ws1.Range("A1:H1").Merge() | Out-Null
    $ws1.Cells.Item(1, 1) = "站点名称（IP：192.168.1.100）"
    $ws1.Cells.Item(1, 1).Font.Bold = $true
    $ws1.Cells.Item(1, 1).Font.Size = 14

    # 表头
    $headers = @("名称", "订货号", "数量", "类型", "序号", "点表说明", "备注", "备注")
    for ($i = 0; $i -lt $headers.Count; $i++) {
        $ws1.Cells.Item(2, $i + 1) = $headers[$i]
        $ws1.Cells.Item(2, $i + 1).Font.Bold = $true
    }

    # 示例数据
    $data = @(
        @("CPU 1214C AC/DC/Rly", "6ES7 214-1BG40-0XB0", "1", "DI_a", "0", "1#冷却阀开反馈", "", ""),
        @("CPU 1214C AC/DC/Rly", "6ES7 214-1BG40-0XB0", "1", "DO_a", "0", "1#冷却阀开控制", "", ""),
        @("SM 1223 16DI/16AO", "6ES7 223-1PL32-0XB0", "1", "DI", "0", "8#冷却阀开反馈", "", ""),
        @("SM 1231 AI4", "6ES7 231-4HD32-0XB0", "1", "AI", "0", "冷却塔进水温度", "4-20mA", ""),
        @("CB 1241 (RS485)", "6ES7 241-1CH30-1XB0", "1", "RS485", "1", "变频器手拉手通讯", "Modbus-RTU", "")
    )
    for ($r = 0; $r -lt $data.Count; $r++) {
        for ($c = 0; $c -lt 8; $c++) {
            $ws1.Cells.Item($r + 3, $c + 1) = $data[$r][$c]
        }
    }

    # 列宽
    $ws1.Columns.Item(1).ColumnWidth = 22
    $ws1.Columns.Item(2).ColumnWidth = 22
    $ws1.Columns.Item(3).ColumnWidth = 8
    $ws1.Columns.Item(4).ColumnWidth = 10
    $ws1.Columns.Item(5).ColumnWidth = 8
    $ws1.Columns.Item(6).ColumnWidth = 26
    $ws1.Columns.Item(7).ColumnWidth = 12
    $ws1.Columns.Item(8).ColumnWidth = 12

    # ===== Sheet2「填写说明」=====
    $ws2 = $wb.Worksheets.Add([System.Reflection.Missing]::Value, $ws1)
    $ws2.Name = "填写说明"

    $guide = @(
        @("列", "含义", "必填", "填写规则"),
        @("A 名称", "模块型号(短名称)", "是", "如 CPU 1214C AC/DC/Rly、SM 1223 16DI/16AO"),
        @("B 订货号", "MLFB", "是", "如 6ES7 214-1BG40-0XB0"),
        @("C 数量", "该模块数量", "是", "通常填 1"),
        @("D 类型", "IO 类型", "是", "DI_a / DI_b / DO_a / DO_b / AI / AO / RS485"),
        @("E 序号", "通道序号", "是", "从 0 递增"),
        @("F 点表说明", "变量名(核心)", "是", "如 1#冷却阀开反馈；空位填 null 或留空"),
        @("G 备注", "信号类型", "否", "4-20mA / DC0-10V"),
        @("H 备注", "附加说明", "否", "可空"),
        @("规则", "每个 sheet = 一站", "", "sheet 名 / 第1行写站名 + IP"),
        @("规则", "预留空位", "", "点表说明填 null 或留空"),
        @("规则", "RS485 通讯点", "", "类型填 RS485，自动跳过不进 IO 变量")
    )
    for ($r = 0; $r -lt $guide.Count; $r++) {
        for ($c = 0; $c -lt 4; $c++) {
            $ws2.Cells.Item($r + 1, $c + 1) = $guide[$r][$c]
        }
    }
    $ws2.Range("A1:D1").Font.Bold = $true
    $ws2.Columns.Item(1).ColumnWidth = 14
    $ws2.Columns.Item(2).ColumnWidth = 20
    $ws2.Columns.Item(3).ColumnWidth = 8
    $ws2.Columns.Item(4).ColumnWidth = 52

    # 保存为 .xlsx（51 = xlOpenXMLWorkbook）
    $wb.SaveAs($OutputPath, 51)
    $wb.Close($false)

    Write-Output "OK: $OutputPath"
}
finally {
    $excel.Quit()
    [System.Runtime.Interopservices.Marshal]::ReleaseComObject($excel) | Out-Null
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
}
