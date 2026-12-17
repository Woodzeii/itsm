using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using itsm.Infrastructure.Persistence;

#nullable disable

namespace itsm.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(ItsmDbContext))]
    [Migration("20261218000000_AddKnowledgeBaseTenantScope")]
    /// <inheritdoc />
    public partial class AddKnowledgeBaseTenantScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "knowledge_base_article_attachments",
                schema: "public",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    article_id = table.Column<int>(type: "integer", nullable: false),
                    uploaded_by_id = table.Column<int>(type: "integer", nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    storage_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    content_type = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_knowledge_base_article_attachments", x => x.id);
                });

            migrationBuilder.AddForeignKey(
                name: "fk_knowledge_base_article_attachments_knowledge_base_articles_article_id",
                schema: "public",
                table: "knowledge_base_article_attachments",
                column: "article_id",
                principalSchema: "public",
                principalTable: "knowledge_base_articles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_knowledge_base_article_attachments_users_uploaded_by_id",
                schema: "public",
                table: "knowledge_base_article_attachments",
                column: "uploaded_by_id",
                principalSchema: "public",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_base_article_attachments_article_id",
                schema: "public",
                table: "knowledge_base_article_attachments",
                column: "article_id");

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_base_article_attachments_uploaded_by_id",
                schema: "public",
                table: "knowledge_base_article_attachments",
                column: "uploaded_by_id");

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
            migrationBuilder.AddColumn<int>(
                name: "created_by_user_id",
                schema: "public",
                table: "knowledge_base_articles",
                type: "integer",
                nullable: true);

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
            migrationBuilder.CreateIndex(
                name: "ix_knowledge_base_articles_created_by_user_id",
                schema: "public",
                table: "knowledge_base_articles",
                column: "created_by_user_id");
            migrationBuilder.AddForeignKey(
                name: "fk_knowledge_base_articles_users_created_by_user_id",
                schema: "public",
                table: "knowledge_base_articles",
                column: "created_by_user_id",
                principalSchema: "public",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "knowledge_base_article_attachments",
                schema: "public");

            migrationBuilder.DropIndex(
                name: "ix_knowledge_base_articles_tenant_id",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropForeignKey(
                name: "fk_knowledge_base_articles_users_created_by_user_id",
                schema: "public",
                table: "knowledge_base_articles");
            migrationBuilder.DropIndex(
                name: "ix_knowledge_base_articles_created_by_user_id",
                schema: "public",
                table: "knowledge_base_articles");

            migrationBuilder.DropColumn(
                name: "created_by_user_id",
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
