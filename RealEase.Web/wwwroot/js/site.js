// site.js - Funcionalidades base para RealEase (Bienes Raíces)


document.addEventListener("DOMContentLoaded", function () {
    const toggleBtn = document.querySelector(".menu-toggle");
    const nav = document.querySelector(".nav-links");

    if (toggleBtn && nav) {
        toggleBtn.addEventListener("click", () => {
            nav.classList.toggle("active");
        });
    }
});


document.querySelectorAll("[data-confirm]").forEach(btn => {
    btn.addEventListener("click", function (e) {
        const message = btn.getAttribute("data-confirm");
        if (!confirm(message)) {
            e.preventDefault();
        }
    });
});


document.querySelectorAll("input, textarea, select").forEach(input => {
    input.addEventListener("focus", function () {
        input.style.borderColor = "#66bb6a";
        input.style.boxShadow = "0 0 5px #66bb6a";
    });
    input.addEventListener("blur", function () {
        input.style.borderColor = "#ccc";
        input.style.boxShadow = "none";
    });
});


document.querySelectorAll(".btn").forEach(btn => {
    btn.addEventListener("mousedown", () => {
        btn.style.transform = "scale(0.97)";
    });
    btn.addEventListener("mouseup", () => {
        btn.style.transform = "scale(1)";
    });
});

// Favoritos persistentes (Supabase / RealEase.API)
(() => {
    const getAntiForgeryToken = () =>
        document.querySelector('#re-global-antiforgery input[name="__RequestVerificationToken"]')?.value
        || document.querySelector('input[name="__RequestVerificationToken"]')?.value
        || '';

    const setFavUi = (btn, active) => {
        btn.classList.toggle('active', active);
        const icon = btn.querySelector('i');
        if (icon) {
            icon.classList.toggle('bi-heart-fill', active);
            icon.classList.toggle('bi-heart', !active);
            icon.classList.toggle('text-danger', active);
        }
        btn.setAttribute('aria-pressed', active ? 'true' : 'false');
    };

    window.toggleFavorite = async (btn, event) => {
        if (event) {
            event.preventDefault();
            event.stopPropagation();
        }
        const isAuth = btn.dataset.authenticated === 'true';
        if (!isAuth) {
            window.location.href = `/Account/Login?returnUrl=${encodeURIComponent(window.location.pathname + window.location.search)}`;
            return;
        }
        const propertyId = Number(btn.dataset.propertyId);
        if (!propertyId) return;

        const currentlyFav = btn.classList.contains('active');
        const token = getAntiForgeryToken();
        const formData = new FormData();
        formData.append('propertyId', String(propertyId));
        formData.append('isFavorite', String(currentlyFav));
        if (token) formData.append('__RequestVerificationToken', token);

        btn.disabled = true;
        try {
            const response = await fetch(`/Favorites/Toggle?propertyId=${propertyId}&isFavorite=${currentlyFav}`, {
                method: 'POST',
                headers: token ? { 'RequestVerificationToken': token } : {},
                body: formData
            });
            if (response.ok) {
                const data = await response.json();
                setFavUi(btn, Boolean(data.isFavorite));
            } else {
                const msg = (await response.text()) || `HTTP ${response.status}`;
                console.error('Error al guardar favorito:', msg);
                alert(`No se pudo guardar el favorito: ${msg}`);
            }
        } catch (err) {
            console.error('Error de red al guardar favorito:', err);
            alert('Error de conexión al guardar el favorito.');
        } finally {
            btn.disabled = false;
        }
    };

    document.addEventListener('DOMContentLoaded', async () => {
        const buttons = Array.from(document.querySelectorAll('.property-fav-btn[data-authenticated="true"]'));
        if (buttons.length === 0) return;

        try {
            const response = await fetch('/Favorites/Ids');
            if (!response.ok) return;
            const ids = new Set(await response.json());
            buttons.forEach(btn => {
                const id = Number(btn.dataset.propertyId);
                setFavUi(btn, ids.has(id));
            });
        } catch {
            // Silently ignore favorite hydration errors on public listing pages.
        }
    });
})();
