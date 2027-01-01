using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;

[DbContext(typeof(AppDb))]
[Migration("20261227000000_AllowPlusRewards")]
public class AllowPlusRewards : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE premium_memberships DROP CONSTRAINT ck_premium_tier;
        ALTER TABLE premium_memberships ADD CONSTRAINT ck_premium_tier CHECK ("Tier" IN (150, 450, 1000, 2000, 2200));
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""
        ALTER TABLE premium_memberships DROP CONSTRAINT ck_premium_tier;
        ALTER TABLE premium_memberships ADD CONSTRAINT ck_premium_tier CHECK ("Tier" IN (450, 1000, 2200));
        """);
}
