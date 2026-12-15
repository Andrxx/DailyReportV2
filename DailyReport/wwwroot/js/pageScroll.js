// Навигация по длинной странице пациентов:
// вниз — сразу в самый низ, к кнопкам печати;
// вверх — к началу страницы отделения (ссылка «Пациенты (Самсон)»),
// не к глобальной шапке приложения.
window.pageScroll = function (direction) {
    if (direction === 'up') {
        var anchor = document.getElementById('patients-page-top');
        if (anchor) {
            anchor.scrollIntoView({ behavior: 'smooth', block: 'start' });
            return;
        }

        window.scrollTo({ top: 0, left: 0, behavior: 'smooth' });
        return;
    }

    var page = document.scrollingElement || document.documentElement;
    window.scrollTo({ top: page.scrollHeight, left: 0, behavior: 'smooth' });
};

// Показать поле ввода на экране и передать в него фокус (например, поле пароля
// под кнопками печати, которое иначе открывается за пределами видимой области).
window.focusAndScroll = function (elementId) {
    var element = document.getElementById(elementId);
    if (!element) {
        return;
    }

    element.scrollIntoView({ behavior: 'smooth', block: 'center' });
    try {
        element.focus({ preventScroll: true });
    } catch (e) {
        element.focus();
    }
    if (typeof element.select === 'function') {
        element.select();
    }
};
