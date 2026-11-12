// Shows whether the email can be registered. Only a hint: the server checks again on submit.
(() => {
  const form = document.querySelector("form[data-validate-email-url]");

  if (!form) {
    return;
  }

  const email = form.querySelector("input[name='Email']");
  const password = form.querySelector("input[name='Password']");
  const confirm = form.querySelector("input[name='ConfirmPassword']");
  const status = document.getElementById("email-status");
  const token = form.querySelector("input[name='__RequestVerificationToken']").value;
  let timer;
  let latest = 0;

  const show = (available) => {
    status.textContent = available === null ? "" : available ? "✓" : "✗";
    status.className = available === null ? "" : available ? "available" : "unavailable";
    status.title = available === null ? "" : available ? "Email is available" : "Email is invalid or already registered";
  };

  const check = async () => {
    const value = email.value.trim();
    const request = ++latest;

    if (!value) {
      show(null);
      return;
    }

    try {
      const response = await fetch(form.dataset.validateEmailUrl, {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json", RequestVerificationToken: token },
        body: JSON.stringify({ email: value }),
      });

      if (request === latest && response.ok) {
        show((await response.json()).available);
      }
    } catch {
      show(null);
    }
  };

  email.addEventListener("input", () => {
    clearTimeout(timer);
    timer = setTimeout(check, 300);
  });

  email.addEventListener("blur", () => {
    clearTimeout(timer);
    check();
  });

  const matchPasswords = () =>
    confirm.setCustomValidity(confirm.value === password.value ? "" : "Passwords do not match.");

  password.addEventListener("input", matchPasswords);
  confirm.addEventListener("input", matchPasswords);
})();
