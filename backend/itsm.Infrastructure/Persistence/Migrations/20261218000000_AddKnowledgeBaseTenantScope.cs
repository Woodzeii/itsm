using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeBaseTenantScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_system_article",
                schema: "public",
                table: "knowledge_base_articles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "tenant_id",
                schema: "public",
                table: "knowledge_base_articles",
                type: "integer",
                nullable: false,
                defaultValue: 0);
            migrationBuilder.AddColumn<string>(
                name: "category",
                schema: "public",
                table: "knowledge_base_articles",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "Инструкции по системе");
            migrationBuilder.AddColumn<string>(
                name: "author_name",
                schema: "public",
                table: "knowledge_base_articles",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "Система");

            migrationBuilder.Sql(
                """
                UPDATE "public"."knowledge_base_articles"
                SET "tenant_id" = 0,
                    "is_system_article" = TRUE;

                INSERT INTO "public"."knowledge_base_articles"
                    ("title", "content", "tenant_id", "is_system_article", "is_published", "created_at", "updated_at")
                VALUES
                    ('Быстрый старт: обзор рабочего пространства Service Desk',
                     '<h2>Обзор рабочего пространства Service Desk</h2><p>Рабочая область объединяет очередь заявок, активы, справочники, отчёты и настройки поддержки.</p><ol><li>Откройте раздел «Заявки» для просмотра очереди.</li><li>Используйте фильтры по статусу, приоритету, исполнителю и SLA.</li><li>Открывайте карточку заявки для просмотра истории, переписки и вложений.</li></ol>',
                     0, TRUE, TRUE, now(), now()),
                    ('Работа с очередью заявок, статусами и SLA',
                     '<h2>Очередь заявок, статусы и SLA</h2><p>Назначайте заявку исполнителю, меняйте статус и контролируйте сроки реакции и решения.</p><ul><li><strong>Новая</strong> — заявка принята в обработку.</li><li><strong>В работе</strong> — исполнение начато.</li><li><strong>Проверка</strong> — решение нужно подтвердить.</li><li><strong>Закрыта</strong> — заявка завершена.</li></ul><p>SLA учитывает рабочие графики и исключения календаря. Не закрывайте заявку без подтверждения результата.</p>',
                     0, TRUE, TRUE, now(), now()),
                    ('Как оформить тикет на ремонт и провести движение актива',
                     '<h2>Ремонт актива</h2><ol><li>Создайте заявку типа «Тикет на ремонт».</li><li>Укажите актив из реестра и опишите неисправность.</li><li>Зафиксируйте передачу актива в ремонт с помощью движения актива.</li><li>После возврата выполните движение обратно и обновите статус заявки.</li></ol>',
                     0, TRUE, TRUE, now(), now()),
                    ('Портал самообслуживания: инструкция для сотрудников',
                     '<h2>Портал самообслуживания</h2><ol><li>Авторизуйтесь в портале.</li><li>Выберите категорию запроса или создайте новую заявку.</li><li>Заполните описание и приложите полезные файлы.</li><li>Отслеживайте статус заявки и отвечайте исполнителю в переписке.</li></ol>',
                     0, TRUE, TRUE, now(), now()),
                    ('Настройка эскалаций, форм и справочников (для администратора)',
                     '<h2>Настройка административных разделов</h2><p>Администратор настраивает справочники, шаблоны форм и правила эскалации.</p><ul><li><strong>Справочники</strong> — значения для статусов, категорий и карточек активов.</li><li><strong>Формы</strong> — поля, обязательность и видимость для типов заявок.</li><li><strong>Эскалации</strong> — условия и ответственные при нарушении SLA.</li></ul>',
                     0, TRUE, TRUE, now(), now());
                """);

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_base_articles_tenant_id",
                schema: "public",
                table: "knowledge_base_articles",
                column: "tenant_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_knowledge_base_articles_tenant_id",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "category",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "author_name",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "is_system_article",
                schema: "public",
                table: "knowledge_base_articles");
        }
    }
}
