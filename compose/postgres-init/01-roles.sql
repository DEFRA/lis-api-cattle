-- Mirrors the roles CDP provisions: lis_api_cattle_ddl (POSTGRES_USER) owns and migrates the schema,
-- lis_api_cattle is the general role the service connects as. CDP creates both itself, so this only
-- creates lis_api_cattle when it is missing.
do
$$
begin
    if not exists (select 1 from pg_roles where rolname = 'lis_api_cattle') then
        create role lis_api_cattle login password 'postgres';
    end if;
end;
$$;
