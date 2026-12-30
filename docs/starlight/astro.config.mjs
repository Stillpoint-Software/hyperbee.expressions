import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import { fileURLToPath } from 'node:url';
import { sidebarFromFrontMatter } from './sidebar.mjs';

const content = fileURLToPath(new URL('../site', import.meta.url));

export default defineConfig({
  site: 'https://stillpoint-software.github.io',
  base: '/hyperbee.expressions',
  // Emit page.html rather than page/index.html, so published links keep working.
  build: { format: 'file' },
  integrations: [
    starlight({
      title: 'Hyperbee Expressions',
      description: 'Async, yield, loops, using, and dependency injection for .NET expression trees.',
      logo: { light: './src/assets/hyperbee-light.svg', dark: './src/assets/hyperbee-dark.svg' },
      social: [
        { icon: 'github', label: 'GitHub', href: 'https://github.com/Stillpoint-Software/hyperbee.expressions' },
      ],
      editLink: { baseUrl: 'https://github.com/Stillpoint-Software/hyperbee.expressions/edit/main/docs/starlight/' },
      markdown: { processedDirs: ['../site'] },
      customCss: [
        '@fontsource-variable/outfit',
        '@fontsource-variable/jetbrains-mono',
        './src/styles/hyperbee.css',
      ],
      routeMiddleware: './src/route-data.ts',
      components: {
        PageTitle: './src/components/PageTitle.astro',
        Footer: './src/components/Footer.astro',
      },
      sidebar: [
        ...sidebarFromFrontMatter(content),
        {
          label: 'Hyperbee Expression Compiler',
          link: 'https://stillpoint-software.github.io/hyperbee.expressions.compiler/',
          attrs: { target: '_blank' },
        },
      ],
    }),
  ],
});
