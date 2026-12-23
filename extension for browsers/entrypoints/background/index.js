export default defineBackground({
  type: 'classic',
  main() {
    importScripts('constants.js', 'actions.js', 'model-limits.js', 'learning.js', 'legacy-background.js');
  },
});
