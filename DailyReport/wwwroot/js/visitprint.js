// Печать «Листа посещения больных» со страницы отделения «Пациенты (Самсон)».
//
// Доска, шапка приложения и ряд кнопок прячутся INLINE-СТИЛЕМ (el.style.display =
// 'none'), а документ показывается inline — как в fireprint.js. Inline-стиль не
// зависит от кэша site.css, специфичности и media-query, поэтому печать работает
// даже если браузер отдал устаревший CSS под прежним ?v=. Класс на <body> и
// инъектируемый <style> оставлены вторым уровнем защиты.
//
// ОРИЕНТАЦИЯ. Лист посещения печатается ТОЛЬКО вертикально (книжная развёртка):
// документ рассчитан на A4 в портретной ориентации. Правило @page живёт в
// инъектируемом <style> и существует только на время печати ЭТОГО документа —
// иначе оно подействовало бы и на обычную печать страницы (Ctrl+P доски, сводки
// и т. п.). В size указана только ориентация, без имени формата, поэтому бумагу
// по-прежнему выбирает принтер. Будущие документы задают свою развёртку так же —
// каждый в своём print-скрипте.
(function () {
    var STYLE_ID = 'visit-print-style';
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
            '@page{size:portrait;margin:6mm 8mm;}' +
            'body.print-visit .visit-sheet{display:block !important;}' +
            'body.print-visit .app-main > *:not(#visit-print){display:none !important;}' +
            'body.print-visit > header{display:none !important;}' +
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

    window.visitPrint = function (printDateText) {
        var sheet = document.getElementById('visit-print');
        if (!sheet) {
            return;
        }

        // Дату печати обновляем прямо перед печатью: не зависим от того,
        // успел ли Blazor перерисовать шапку после нажатия кнопки.
        var dateLine = sheet.querySelector('.visit-print-date');
        if (dateLine && printDateText) {
            dateLine.textContent = 'Дата и время печати: ' + printDateText;
        }

        var body = document.body;
        ensureStyle();
        restore();
        body.classList.add('print-visit');

        // Всё содержимое страницы, кроме самого документа, на бумаге не нужно.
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
            body.classList.remove('print-visit');
            // @page с ориентацией снимается вместе со стилем: после печати
            // страница должна печататься как обычно (Ctrl+P доски — альбомная
            // по настройкам принтера).
            removeStyle();
            window.removeEventListener('afterprint', cleanup);
        }

        // Снимаем режим по afterprint: в Chrome window.print() блокирующий,
        // поэтому документ держится всё время открытого диалога печати.
        window.addEventListener('afterprint', cleanup);
        window.print();
    };
})();
