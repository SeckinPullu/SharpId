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
  const states = {
    unknown: { text: "", className: "", title: "" },
    available: { text: "✓", className: "available", title: "Email is available" },
    unavailable: { text: "✗", className: "unavailable", title: "Email is invalid or already registered" },
  };
  let timer;
  let sequence = 0;

  const show = (state) => {
    status.textContent = states[state].text;
    status.className = states[state].className;
    status.title = states[state].title;
  };

  const check = async () => {
    const value = email.value.trim();
    const current = ++sequence;

    if (!value) {
      show("unknown");
      return;
    }

    try {
      const response = await fetch(form.dataset.validateEmailUrl, {
        method: "POST",
        credentials: "same-origin",
        headers: { "Content-Type": "application/json", RequestVerificationToken: token },
        body: JSON.stringify({ email: value }),
      });

      if (current === sequence && response.ok) {
        show((await response.json()).available ? "available" : "unavailable");
      }
    } catch {
      show("unknown");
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
