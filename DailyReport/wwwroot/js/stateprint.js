// Печать «Листа состояния» со страницы отделения «Пациенты (Самсон)».
//
// Устроено как visitprint.js / patientlistprint.js: доска и шапка прячутся
// INLINE-СТИЛЕМ, документ показывается inline — печать не зависит от кэша
// site.css и media-query.
//
// ОРИЕНТАЦИЯ. Лист рассчитан на A4 горизонтально (альбомная), чтобы
// разместить расширенные колонки измерений и примечание. Правило @page живёт
// в инъектируемом <style> и существует только на время печати ЭТОГО документа:
// после afterprint оно снимается, чтобы Ctrl+P доски печатался как обычно.
(function () {
    var STYLE_ID = 'state-print-style';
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
            '@page{size:landscape;margin:6mm;}' +
            'body.print-state .state-sheet{display:block !important;}' +
            'body.print-state .app-main > *:not(#state-print){display:none !important;}' +
            'body.print-state > header{display:none !important;}' +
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

    window.statePrint = function () {
        var sheet = document.getElementById('state-print');
        if (!sheet) {
            return;
        }

        var body = document.body;
        ensureStyle();
        restore();
        body.classList.add('print-state');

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
            body.classList.remove('print-state');
            removeStyle();
            window.removeEventListener('afterprint', cleanup);
        }

        // Снимаем режим по afterprint: в Chrome window.print() блокирующий,
        // поэтому документ держится всё время открытого диалога печати.
        window.addEventListener('afterprint', cleanup);
        window.print();
    };
})();
