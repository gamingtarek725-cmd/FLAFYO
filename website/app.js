(() => {
  const button = document.getElementById("language");
  let language = "ar";
  try { if (localStorage.getItem("flafyo-language") === "en") language = "en"; } catch {}
  function render() {
    document.documentElement.lang = language;
    document.documentElement.dir = language === "ar" ? "rtl" : "ltr";
    document.querySelectorAll("[data-ar][data-en]").forEach(element => {
      element.textContent = element.dataset[language];
    });
    button.textContent = language === "ar" ? "EN" : "عربي";
    button.setAttribute("aria-label", language === "ar" ? "Switch to English" : "التبديل للعربية");
  }
  button.addEventListener("click", () => {
    language = language === "ar" ? "en" : "ar";
    try { localStorage.setItem("flafyo-language", language); } catch {}
    render();
  });
  render();
})();
