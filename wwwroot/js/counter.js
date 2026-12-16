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
            counterButton.setAttribute("aria-label", `Count one for Category ${index + 1}. Current count: ${count}`);
        });
    } catch (error) {
        document.querySelector("#counter-status").textContent = "Count could not be saved. Please try again.";
        console.error(error);
    } finally {
        const targetReached = Number(document.querySelector("#total-count").textContent) >= Number(document.querySelector("#target-count").textContent);
        counterButtons.forEach((counterButton) => { counterButton.disabled = targetReached; });
    }
});
