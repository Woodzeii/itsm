using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReplaceKnowledgeBaseSeedArticles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "public"."knowledge_base_articles"
                WHERE "is_system_article" = TRUE
                  AND "title" IN (
                    'Быстрый старт: обзор рабочего пространства Service Desk',
                    'Работа с очередью заявок, статусами и SLA',
                    'Как оформить тикет на ремонт и провести движение актива',
                    'Портал самообслуживания: инструкция для сотрудников',
                    'Настройка эскалаций, форм и справочников (для администратора)'
                  );

                DELETE FROM "public"."knowledge_base_categories"
                WHERE "name" IN (
                    'Инструкции по системе',
                    'Регламенты ТП',
                    'Оборудование'
                );

                INSERT INTO "public"."knowledge_base_categories" ("tenant_id", "name", "created_at")
                SELECT tenant.id, categories.name, now()
                FROM "public"."tenants" tenant
                CROSS JOIN (VALUES ('Общее о системе'), ('Админам о системе')) AS categories(name)
                ON CONFLICT ("tenant_id", "name") DO NOTHING;

                INSERT INTO "public"."knowledge_base_categories" ("tenant_id", "name", "created_at")
                VALUES (0, 'Общее о системе', now()), (0, 'Админам о системе', now())
                ON CONFLICT ("tenant_id", "name") DO NOTHING;

                UPDATE "public"."knowledge_base_articles"
                SET "category" = 'Общее о системе'
                WHERE "is_system_article" = TRUE
                  AND "title" IN (
                    'Быстрый старт: обзор рабочего пространства Service Desk',
                    'Работа с очередью заявок, статусами и SLA',
                    'Как оформить тикет на ремонт и провести движение актива',
                    'Настройка справочников, форм и правил эскалации (краткий обзор)',
                    'Портал самообслуживания: инструкция для сотрудников'
                  );

                UPDATE "public"."knowledge_base_articles"
                SET "category" = 'Админам о системе'
                WHERE "is_system_article" = TRUE
                  AND "title" IN (
                    'Чек-лист первичной настройки системы ITSM NC (для администратора)',
                    'Настройка Service Desk: критичность, статусы, SLA и права доступа',
                    'Конструктор форм и настройка правил эскалации',
                    'Управление пользователями, ролями и безопасностью (раздел «Пользователи»)'
                  );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
