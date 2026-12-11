// Выпадающий список статусов на доске «Пациенты (Самсон)».
// Нативный <details> закрывается только собственным <summary>, поэтому
// при клике мимо списка, по другому селектору или уходе фокуса (Tab, Esc)
// закрываем открытые списки вручную.
(function () {
    function closeAll(except) {
        document.querySelectorAll('details.samson-statuses[open]').forEach(function (details) {
            if (details !== except) {
                details.open = false;
            }
        });
    }

    // pointerdown, а не click: старый список закрывается до того, как
    // откроется селектор, по которому щёлкнули.
    document.addEventListener('pointerdown', function (event) {
        var inside = event.target.closest
            ? event.target.closest('details.samson-statuses')
            : null;
        closeAll(inside);
    }, true);

    // Фокус ушёл из открытого списка (Tab или программный фокус). События
    // с body игнорируем: клик по пустому месту и перерисовку Blazor
    // обрабатывает pointerdown выше, а ложное закрытие после установки
    // чекбокса нам не нужно.
    document.addEventListener('focusin', function (event) {
        var target = event.target;
        if (!(target instanceof Element) || target === document.body) {
            return;
        }

        if (!target.closest('details.samson-statuses')) {
            closeAll(null);
        }
    });

    document.addEventListener('keydown', function (event) {
        if (event.key !== 'Escape') {
            return;
        }

        var open = document.querySelector('details.samson-statuses[open]');
        if (!open) {
            return;
        }

        open.open = false;
        var summary = open.querySelector('summary');
        if (summary) {
            summary.focus();
        }
    });
})();
