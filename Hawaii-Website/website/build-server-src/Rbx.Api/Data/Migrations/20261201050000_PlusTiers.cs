using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261201050000_PlusTiers")]
public class PlusTiers : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE premium_memberships DROP CONSTRAINT ck_premium_tier;
        UPDATE premium_memberships SET "Tier"=CASE WHEN "Tier"=150 THEN 450 WHEN "Tier"=2000 THEN 2200 WHEN "Tier" IN (450,1000,2200) THEN "Tier" ELSE 450 END;
        ALTER TABLE premium_memberships ADD CONSTRAINT ck_premium_tier CHECK ("Tier" IN (450,1000,2200));
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        ALTER TABLE premium_memberships DROP CONSTRAINT ck_premium_tier;
        UPDATE premium_memberships SET "Tier"=450;
        ALTER TABLE premium_memberships ADD CONSTRAINT ck_premium_tier CHECK ("Tier" IN (450,1000,2200));
        """);
}
