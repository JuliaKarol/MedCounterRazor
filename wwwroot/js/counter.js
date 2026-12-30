let isSubmittingNavigatingForm = false;

document.addEventListener("submit", (event) => {
    const form = event.target.closest("form");
    if (form && !form.matches("[data-count-form]")) {
        isSubmittingNavigatingForm = true;
    }
});

window.addEventListener("pagehide", () => {
    if (isSubmittingNavigatingForm) {
        return;
    }

    const token = document.querySelector("#discard-antiforgery input[name='__RequestVerificationToken']")?.value;
    if (!token) {
        return;
    }

    const body = new URLSearchParams({ __RequestVerificationToken: token });
    fetch("/?handler=Discard", {
        method: "POST",
        body,
        credentials: "same-origin",
        keepalive: true
    }).catch((error) => console.error("Could not discard the unfinished count.", error));
});

document.addEventListener("submit", async (event) => {
    const form = event.target.closest("form[data-count-form]");
    if (!form) {
        return;
    }

    event.preventDefault();
    const button = form.querySelector("button[type='submit']");
    if (button.disabled) {
        return;
    }

    const counterButtons = [...document.querySelectorAll("[data-count-form] button[type='submit']")];
    counterButtons.forEach((counterButton) => { counterButton.disabled = true; });
    try {
        const response = await fetch(form.action, {
            method: "POST",
            body: new FormData(form),
            headers: { "X-Requested-With": "XMLHttpRequest" },
            credentials: "same-origin"
        });
        if (!response.ok) {
            throw new Error(`Count request failed (${response.status}).`);
        }

        const state = await response.json();
        document.querySelector("#total-count").textContent = state.total;
        document.querySelector("#target-count").textContent = state.target;
        document.querySelector("#count-progress").setAttribute("aria-valuenow", state.total);
        document.querySelector("#count-progress-bar").style.width = `${state.progressPercent}%`;
        document.querySelector("#counter-status").textContent = state.statusMessage ?? "";

        document.querySelectorAll("[data-count-form]").forEach((counterForm, index) => {
            const count = state.counts[index];
            const counterButton = counterForm.querySelector("button[type='submit']");
            counterForm.querySelector("[data-category-count]").textContent = count;
            counterButton.disabled = state.targetReached;
            counterButton.setAttribute("aria-label", `Count one for ${state.categoryNames[index]}. Current count: ${count}`);
        });

        if (state.patientType && state.targetReached) {
            window.location.reload();
        }
    } catch (error) {
        document.querySelector("#counter-status").textContent = "Count could not be saved. Please try again.";
        console.error(error);
    } finally {
        const targetReached = Number(document.querySelector("#total-count").textContent) >= Number(document.querySelector("#target-count").textContent);
        counterButtons.forEach((counterButton) => { counterButton.disabled = targetReached; });
    }
});
