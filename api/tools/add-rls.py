#!/usr/bin/env python3
"""Adds row-level security to every new tenant-owned table in an EF Core migration.

Usage: python3 tools/add-rls.py src/Platform.Api/Migrations/<timestamp>_<Name>.cs
Finds CreateTable calls whose columns include tenant_id and appends RowLevelSecurity.Enable for each at the end
of Up(). Run it once right after `dotnet ef migrations add`.
"""
import re
import sys

path = sys.argv[1]
source = open(path).read()
if "RowLevelSecurity.Enable" in source:
    sys.exit(f"{path} already has row-level security")

tables = []
for match in re.finditer(r'CreateTable\(\s*name: "(\w+)",\s*schema: "(\w+)",(.*?)constraints:', source, re.S):
    name, schema, body = match.groups()
    if "tenant_id = table.Column" in body:
        tables.append((schema, name))

if not tables:
    sys.exit("no tenant-owned tables found")

lines = source.split("\n")
up = next(i for i, line in enumerate(lines) if "protected override void Up" in line)
end = next(i for i in range(up, len(lines)) if lines[i] == "        }")
block = ["", "            foreach (var (schema, table) in TenantTables)", "            {",
         "                migrationBuilder.Sql(RowLevelSecurity.Enable(schema, table));", "            }"]
lines[end:end] = block
cls = next(i for i, line in enumerate(lines) if "public partial class" in line)
decl = ["        private static readonly (string Schema, string Table)[] TenantTables =", "        ["]
decl += [f'            ("{s}", "{t}"),' for s, t in tables]
decl += ["        ];", ""]
lines[cls + 2:cls + 2] = decl
result = "\n".join(lines).replace(
    "using Microsoft.EntityFrameworkCore.Migrations;",
    "using Microsoft.EntityFrameworkCore.Migrations;\nusing Platform.SharedKernel.Persistence;", 1)
open(path, "w").write(result)
print(f"row-level security added for {len(tables)} tables:", ", ".join(f"{s}.{t}" for s, t in tables))
