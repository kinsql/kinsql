<#
.SYNOPSIS
Writes the SQL of a database like the one of a big business application: 720 invented tables with their keys and 1.4 million rows.
Run it only in a test server.

.EXAMPLE
tools/bench/tables.ps1 | mariadb -h127.0.0.1 -P3306 -uroot -p
#>
param([int]$Tables = 720)
$parts = 'account', 'contact', 'lead', 'deal', 'invoice', 'payment', 'ticket', 'campaign', 'product', 'stock', 'route', 'contract'
$kinds = 'header', 'line', 'note', 'file', 'log', 'tag', 'rule', 'state', 'share', 'draft'
$types = 'VARCHAR(80)', 'INT', 'DECIMAL(12,2)', 'DATETIME', 'TEXT', 'TINYINT(1)', 'DATE', 'DOUBLE', 'VARCHAR(255)', 'BIGINT'
$values = "CONCAT('Text ', n)", 'n * 7', 'n * 0.37', "'2024-01-01' + INTERVAL n MINUTE", "REPEAT('long text ', 1 + n % 20)", 'n % 2', "'2025-01-01' + INTERVAL n % 365 DAY", 'n / 7', "IF(n % 3 = 0, NULL, CONCAT('Value ', n))", 'n * 100003'
function Name($i) { 'crm_{0}_{1}_{2:000}' -f $parts[$i % 12], $kinds[[Math]::Floor($i / 12) % 10], $i }
'DROP DATABASE IF EXISTS kinsql_test_tables; CREATE DATABASE kinsql_test_tables CHARACTER SET utf8mb4; USE kinsql_test_tables;'
'SET SESSION foreign_key_checks = 0;'
'CREATE TEMPORARY TABLE numbers (n INT PRIMARY KEY); INSERT INTO numbers WITH RECURSIVE r AS (SELECT 1 n UNION ALL SELECT n + 1 FROM r WHERE n < 1000) SELECT n FROM r;'
'CREATE TEMPORARY TABLE more (n INT PRIMARY KEY); INSERT INTO more SELECT a.n * 1000 + b.n FROM numbers a JOIN numbers b WHERE a.n <= 20;'
for ($i = 0; $i -lt $Tables; $i++) {
    $count = 6 + $i % 30
    $columns = for ($c = 0; $c -lt $count; $c++) { "field_$c $($types[($c + $i) % 10])" }
    $fields = for ($c = 0; $c -lt $count; $c++) { $values[($c + $i) % 10] }
    $parent = [Math]::Floor($i / 6)
    $key = if ($i -gt 0) { ", INDEX parent_$i (parent_id), CONSTRAINT parent_of_$i FOREIGN KEY (parent_id) REFERENCES $(Name $parent) (id)" }
    "CREATE TABLE $(Name $i) (id INT NOT NULL AUTO_INCREMENT PRIMARY KEY, parent_id INT NOT NULL, $($columns -join ', ')$key) COMMENT 'Invented table $i';"
    # One in twenty is big.
    $from = if ($i % 20 -eq 0) { 'more' } else { 'numbers' }
    "INSERT INTO $(Name $i) SELECT NULL, 1 + n % 1000, $($fields -join ', ') FROM $from;"
}
'ANALYZE TABLE ' + ((0..($Tables - 1) | ForEach-Object { Name $_ }) -join ', ') + ';'
