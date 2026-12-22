(function () {
    'use strict';

    function initPasswordToggles() {
        document.querySelectorAll('[data-password-toggle]').forEach(function (button) {
            if (button.dataset.bound === 'true') {
                return;
            }

            button.dataset.bound = 'true';
            button.addEventListener('click', function () {
                var input = document.getElementById(button.getAttribute('data-password-toggle'));
                if (!input) {
                    return;
                }

                var show = input.type === 'password';
                input.type = show ? 'text' : 'password';
                button.textContent = show ? 'Скрыть' : 'Показать';
                button.setAttribute('aria-label', show ? 'Скрыть пароль' : 'Показать пароль');
                button.setAttribute('aria-pressed', show ? 'true' : 'false');
                input.focus();
            });
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initPasswordToggles);
    } else {
        initPasswordToggles();
    }
})();
