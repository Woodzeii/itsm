using System.Security.Cryptography;
using System.Text;
using itsm.Domain.Entities;

namespace itsm.Infrastructure.Persistence;

internal static class BuiltInKnowledge
{
    internal sealed record Article(string Title, string Category, string Content);

    internal static string CategoryColor(string category) => category switch
    {
        "Портал сотрудника" => "#0F766E",
        "Работа с заявками" => "#2563EB",
        "Эскалации и отчёты" => "#B45309",
        "Активы и ремонт" => "#7C3AED",
        "Настройка заявок и SLA" => "#0369A1",
        "Формы и справочники" => "#BE185D",
        "Ведение базы знаний" => "#047857",
        "Админам о системе" => "#4338CA",
        _ => "#64748B"
    };

    // One Markdown file per category. Each level-two heading starts an independent article.
    internal static IEnumerable<Article> Read()
    {
        var assembly = typeof(BuiltInKnowledge).Assembly;
        foreach (var resource in assembly.GetManifestResourceNames()
                     .Where(name => name.StartsWith("KnowledgeBase.", StringComparison.Ordinal) && name.EndsWith(".md"))
                     .Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            var sections = reader.ReadToEnd().ReplaceLineEndings("\n").Split("\n## ");
            var category = sections[0].TrimStart('#', ' ').Trim();
            foreach (var section in sections.Skip(1))
            {
                var parts = section.Split('\n', 2);
                yield return new Article(parts[0].Trim(), category, parts[1].Trim());
            }
        }
    }

    // Only upgrade the original stock text. Keep local edits, article IDs, publication flags and attachments.
    private static readonly Dictionary<string, (string Title, string Digest)> PreviousEdition = new()
    {
            ["С чего начать работу в ITSM NC"] =
                ("Быстрый старт: обзор рабочего пространства Service Desk",
                 "5E3DA3083D9A45E7230D9E173F9FE747D21CBD4CCFAE560141B3C019CC6C86EF"),
            ["Как взять заявку в работу и передать решение на проверку"] =
                ("Работа с очередью заявок, статусами и SLA",
                 "8215F0B2FA537C0491A5EB1539F7D14EB2CC2FF28A118288C0C89BD35E64E67C"),
            ["Как отправить оборудование в ремонт"] =
                ("Как оформить тикет на ремонт и провести движение актива",
                 "044CC566251966BFBB6C6FE849187B3B68ED6A171998159BEF0FB0875217D111"),
            ["Где менять настройки и как отменить несохранённые изменения"] =
                ("Настройка справочников, форм и правил эскалации (краткий обзор)",
                 "3B357EE461650E7DDC46C30DF63A9E56FEEE56ECE3C58E10481360A9710655DE"),
            ["Как создать заявку на портале и получить её номер"] =
                ("Портал самообслуживания: инструкция для сотрудников",
                 "32C3000DB1E2C774483101DDC7C8D999347FABB55806137015DEC86B6A12D127"),
            ["Как подготовить Service Desk к запуску"] =
                ("Чек-лист первичной настройки системы ITSM NC (для администратора)",
                 "638F073BA8E67CC3383A76EA835269BD9E00BABEEF25571FEE12E43937DFF420"),
            ["Как настроить матрицу SLA и скопировать сроки между типами"] =
                ("Настройка Service Desk: критичность, статусы, SLA и права доступа",
                 "56F4572A5C5D52C1B8909635C7A2C3518C78C77377F1022A47AB1039468267AF"),
            ["Как добавить поле в форму одного типа или во все заявки"] =
                ("Конструктор форм и настройка правил эскалации",
                 "F457BAA68B6EA157CE68DF8FFF38CA8214DFC15056EC04994D72B5007EB58A57"),
            ["Как создать пользователя и назначить ему роль"] =
                ("Управление пользователями, ролями и безопасностью (раздел «Пользователи»)",
                 "61EE4A5EC36714AAB89A4E5143C39A95DAD22DF32B34042F6A643F02EFED5B40"),
    };

    internal static KnowledgeArticle? FindOriginal(Article article, IEnumerable<KnowledgeArticle> existing)
    {
        if (!PreviousEdition.TryGetValue(article.Title, out var previous)) return null;
        return existing.FirstOrDefault(row => row.Title == previous.Title &&
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.Content.ReplaceLineEndings("\n").Trim())))
                == previous.Digest);
    }
}
