using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RealEase.Persistence.Context;

#nullable disable

namespace RealEase.Persistence.Migrations;

[DbContext(typeof(RealEaseDbContext))]
[Migration("20261121100000_EnforceAgentInquiryIntegrity")]
public sealed class EnforceAgentInquiryIntegrity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Older installations may have created this table through either the
        // EF migration or the SQL script, with different generated constraint names.
        migrationBuilder.Sql("""
            ALTER TABLE public.agent_inquiries
                ALTER COLUMN status SET DEFAULT 'pending';

            UPDATE public.agent_inquiries inquiry
            SET property_id = NULL
            WHERE property_id IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM public.properties property WHERE property.id = inquiry.property_id);

            UPDATE public.agent_inquiries inquiry
            SET agent_id = NULL
            WHERE agent_id IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM public.users user_profile WHERE user_profile.id = inquiry.agent_id);

            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint
                    WHERE conrelid = 'public.agent_inquiries'::regclass
                      AND conname IN ('ck_agent_inquiries_intent', 'agent_inquiries_intent_check')) THEN
                    ALTER TABLE public.agent_inquiries
                        ADD CONSTRAINT ck_agent_inquiries_intent CHECK (intent IN ('rent', 'sell'));
                END IF;
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint
                    WHERE conrelid = 'public.agent_inquiries'::regclass
                      AND conname IN ('fk_agent_inquiries_properties_property_id', 'agent_inquiries_property_id_fkey')) THEN
                    ALTER TABLE public.agent_inquiries
                        ADD CONSTRAINT fk_agent_inquiries_properties_property_id
                        FOREIGN KEY (property_id) REFERENCES public.properties(id) ON DELETE SET NULL;
                END IF;
                IF NOT EXISTS (
                    SELECT 1 FROM pg_constraint
                    WHERE conrelid = 'public.agent_inquiries'::regclass
                      AND conname IN ('fk_agent_inquiries_users_agent_id', 'agent_inquiries_agent_id_fkey')) THEN
                    ALTER TABLE public.agent_inquiries
                        ADD CONSTRAINT fk_agent_inquiries_users_agent_id
                        FOREIGN KEY (agent_id) REFERENCES public.users(id) ON DELETE SET NULL;
                END IF;
            END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE public.agent_inquiries
                DROP CONSTRAINT IF EXISTS ck_agent_inquiries_intent,
                DROP CONSTRAINT IF EXISTS fk_agent_inquiries_properties_property_id,
                DROP CONSTRAINT IF EXISTS fk_agent_inquiries_users_agent_id;
            """);
    }
}
