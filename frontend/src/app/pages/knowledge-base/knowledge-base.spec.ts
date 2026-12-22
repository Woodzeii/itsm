import { searchArticles } from './knowledge-base';

describe('knowledge base search', () => {
    const articles = [
        { title: 'Права ролей', category: 'Настройки', content: 'Доступ к отчётам и CSV' },
        { title: 'Как скачать отчёт', category: 'Отчёты', content: 'Выберите период и формат CSV' },
        { title: 'Доступ к отчётам', category: 'Настройки', content: 'Выберите роль' },
    ];

    it('matches separate words across title, category and body regardless of case and ё', () => {
        expect(searchArticles(articles, '  csv   ОТЧЕТ  ')).toEqual([articles[1], articles[0]]);
        expect(searchArticles(articles, 'настройки csv')).toEqual([articles[0]]);
    });

    it('prioritizes a phrase in the title and preserves list order when cleared', () => {
        expect(searchArticles(articles, 'доступ к отчетам')[0]).toBe(articles[2]);
        expect(searchArticles(articles, '   ')).toEqual(articles);
        expect(searchArticles(articles, 'отчёт принтер')).toEqual([]);
    });
});
