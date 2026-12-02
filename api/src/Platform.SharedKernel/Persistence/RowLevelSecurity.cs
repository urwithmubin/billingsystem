namespace Platform.SharedKernel.Persistence;

/// <summary>
/// SQL used by migrations for every tenant-owned table: a foreign key to core.tenants and a row-level security
/// policy. FORCE makes the policy apply to the table owner too, so only a superuser can bypass it.
/// </summary>
public static class RowLevelSecurity
{
    public static string Enable(string schema, string table) => $"""
        ALTER TABLE {schema}.{table}
            ADD CONSTRAINT fk_{table}_tenant FOREIGN KEY (tenant_id) REFERENCES core.tenants (id) ON DELETE RESTRICT;
        ALTER TABLE {schema}.{table} ENABLE ROW LEVEL SECURITY;
        ALTER TABLE {schema}.{table} FORCE ROW LEVEL SECURITY;
        CREATE POLICY tenant_isolation ON {schema}.{table}
            USING (tenant_id = NULLIF(current_setting('{TenantConnectionInterceptor.SettingName}', true), '')::uuid)
            WITH CHECK (tenant_id = NULLIF(current_setting('{TenantConnectionInterceptor.SettingName}', true), '')::uuid);
        """;

    public static string Disable(string schema, string table) => $"""
        ALTER TABLE {schema}.{table} DROP CONSTRAINT IF EXISTS fk_{table}_tenant;
        DROP POLICY IF EXISTS tenant_isolation ON {schema}.{table};
        ALTER TABLE {schema}.{table} NO FORCE ROW LEVEL SECURITY;
        ALTER TABLE {schema}.{table} DISABLE ROW LEVEL SECURITY;
        """;
}
