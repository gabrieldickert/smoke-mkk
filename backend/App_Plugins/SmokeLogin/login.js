// appEntryPoint (docs/PLAN.md §5.8): loads before sign-in (allowPublicAccess) and adds the login stylesheet once.
// The sheet only sets --umb-login-* properties, which nothing outside the login screen reads.
export const onInit = () => {
  if (document.getElementById('smoke-login-css')) return;
  const link = document.createElement('link');
  link.id = 'smoke-login-css';
  link.rel = 'stylesheet';
  link.href = '/App_Plugins/SmokeLogin/login.css';
  document.head.appendChild(link);
};
