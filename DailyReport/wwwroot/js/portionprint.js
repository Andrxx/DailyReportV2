// Печать «Порционника» (форма № 1-84) со страницы отделения «Пациенты (Самсон)».
//
// Как и visitprint.js, доска и шапка прячутся INLINE-СТИЛЕМ, а бланк
// показывается inline: так печать не зависит от кэша site.css и media-query.
//
// ОРИЕНТАЦИЯ. Бланк рассчитан на A4 только вертикально (книжная). @page живёт
// в инъектируемом <style> и существует только на время печати ЭТОГО документа:
// после afterprint он снимается, чтобы Ctrl+P доски печатался как обычно.
// Поля 6 мм — это максимум ширины для 11 колонок и одновременно запас по
// высоте, чтобы 27 строк и подписи уложились в один лист.
(function () {
    var STYLE_ID = 'portion-print-style';
    var hidden = [];

    function removeStyle() {
        var existing = document.getElementById(STYLE_ID);
        if (existing) {
            existing.parentNode.removeChild(existing);
        }
    }

    function ensureStyle() {
        removeStyle();
        var style = document.createElement('style');
        style.id = STYLE_ID;
        style.textContent =
            '@media print {' +
            '@page{size:portrait;margin:6mm;}' +
            'body.print-portion .portion-sheet{display:block !important;}' +
            'body.print-portion .app-main > *:not(#portion-print){display:none !important;}' +
            'body.print-portion > header{display:none !important;}' +
            '}';
        document.head.appendChild(style);
    }

    function hide(el) {
        if (!el) {
            return;
        }
        hidden.push({ el: el, prev: el.style.display });
        el.style.display = 'none';
    }

    function restore() {
        for (var i = 0; i < hidden.length; i++) {
            hidden[i].el.style.display = hidden[i].prev;
        }
        hidden = [];
    }

    window.portionPrint = function (timeText, dateText, dutyNurse) {
        var sheet = document.getElementById('portion-print');
        if (!sheet) {
            return;
        }

        // Фактическое время нажатия «Печать» приходит из C# (ReportingCalendar),
        // а не берётся из часов браузера.
        var time = sheet.querySelector('[data-portion-time]');
        if (time && timeText) {
            time.textContent = timeText;
        }

        var date = sheet.querySelector('[data-portion-date]');
        if (date && dateText) {
            date.textContent = dateText;
        }

        // Дежурная м/с могла измениться после загрузки доски — C# перечитывает
        // её перед печатью и передаёт сюда. Пустая строка допустима.
        var nurse = sheet.querySelector('[data-portion-duty-nurse]');
        if (nurse && typeof dutyNurse !== 'undefined') {
            nurse.textContent = dutyNurse || '';
        }

        var body = document.body;
        ensureStyle();
        restore();
        body.classList.add('print-portion');

        // Всё содержимое страницы, кроме самого бланка, на бумаге не нужно.
        var main = document.querySelector('main.app-main');
        if (main) {
            Array.prototype.forEach.call(main.children, function (el) {
                if (el !== sheet) {
                    hide(el);
                }
            });
        }

        hide(document.querySelector('body > header'));

        var sheetPrev = sheet.style.display;
        sheet.style.display = 'block';

        function cleanup() {
            sheet.style.display = sheetPrev;
            restore();
            body.classList.remove('print-portion');
            removeStyle();
            window.removeEventListener('afterprint', cleanup);
        }

        // Снимаем режим по afterprint: в Chrome window.print() блокирующий,
        // поэтому бланк держится всё время открытого диалога печати.
        window.addEventListener('afterprint', cleanup);
        window.print();
    };

    // Печать заблокирована: подсвечиваем предупреждение над кнопками, чтобы было
    // видно, почему форма не открылась. Повторное нажатие перезапускает анимацию.
    // elementId — конкретный баннер: общий (диета/финансирование) или только
    // для порционника (возраст).
    window.printWarningFocus = function (elementId) {
        var warning = document.getElementById(elementId);
        if (!warning) {
            return;
        }

        warning.scrollIntoView({ behavior: 'smooth', block: 'center' });
        warning.classList.remove('print-warning--pulse');
        void warning.offsetWidth;
        warning.classList.add('print-warning--pulse');

        if (warning.focus) {
            warning.focus({ preventScroll: true });
        }
    };
})();
