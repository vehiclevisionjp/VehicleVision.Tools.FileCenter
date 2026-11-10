declare module 'uikit/dist/js/uikit-icons' {
  import UIkit from 'uikit';
  const icons: Parameters<typeof UIkit.use>[0];
  export default icons;
}
