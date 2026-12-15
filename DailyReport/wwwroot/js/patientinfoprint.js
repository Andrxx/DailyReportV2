// Печать документа «Сведения о пациентах» со страницы отделения
// «Пациенты (Самсон)». Отдельный скрипт: существующие печатные формы
// («Список пациентов», «Лист посещения», «Лист состояния») не меняются.
//
// Устроено как patientlistprint.js: доска и шапка прячутся INLINE-СТИЛЕМ,
// документ показывается inline — печать не зависит от кэша site.css.
//
// ОРИЕНТАЦИЯ. Документ рассчитан на 12 колонок и лучше всего смотрится
// альбомно, но size в @page НЕ задаётся (решение 14.12.2026): ориентацию
// выбирает пользователь в диалоге печати, одинаково для всех печатных форм.
// Правило @page живёт в инъектируемом <style> и существует только на время
// печати ЭТОГО документа: после afterprint оно снимается.
(function () {
    var STYLE_ID = 'patient-info-print-style';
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
            '@page{margin:8mm;}' +
            'body.print-patient-info .patient-info-sheet{display:block !important;}' +
            'body.print-patient-info .app-main > *:not(#patient-info-print){display:none !important;}' +
            'body.print-patient-info > header{display:none !important;}' +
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

    window.patientInfoPrint = function (formedAtText) {
        var sheet = document.getElementById('patient-info-print');
        if (!sheet) {
            return;
        }

        // Время формирования обновляем прямо перед печатью: не зависим от того,
        // успел ли Blazor перерисовать шапку после нажатия кнопки.
        var formed = sheet.querySelector('.patient-info-formed');
        if (formed && formedAtText) {
            formed.textContent = 'сформировано ' + formedAtText;
        }

        var body = document.body;
        ensureStyle();
        restore();
        body.classList.add('print-patient-info');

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
            body.classList.remove('print-patient-info');
            removeStyle();
            window.removeEventListener('afterprint', cleanup);
        }

        // Снимаем режим по afterprint: в Chrome window.print() блокирующий,
        // поэтому документ держится всё время открытого диалога печати.
        window.addEventListener('afterprint', cleanup);
        window.print();
    };
})();
