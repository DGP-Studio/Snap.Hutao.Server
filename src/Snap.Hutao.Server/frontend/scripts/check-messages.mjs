import { readFileSync } from 'node:fs';
import { parse, TYPE } from '@formatjs/icu-messageformat-parser';

function collectMessages(language) {
  const messages = JSON.parse(readFileSync(new URL('../messages/' + language + '.json', import.meta.url), 'utf8'));
  const signatures = new Map();

  function collectArguments(elements, argumentsByName) {
    for (const element of elements) {
      if (element.type === TYPE.literal || element.type === TYPE.pound) continue;
      const name = element.value;
      const types = argumentsByName.get(name) ?? new Set();
      types.add(element.type);
      argumentsByName.set(name, types);
      if (element.type === TYPE.tag) collectArguments(element.children, argumentsByName);
      if (element.type === TYPE.plural || element.type === TYPE.select) {
        for (const choice of Object.values(element.options)) collectArguments(choice.value, argumentsByName);
      }
    }
  }

  function visit(node, parent = '') {
    for (const [name, value] of Object.entries(node)) {
      const key = parent + name;
      if (typeof value === 'string') {
        const argumentsByName = new Map();
        try {
          collectArguments(parse(value), argumentsByName);
        } catch (error) {
          throw new Error(language + ' ' + key + ': ' + error.message, { cause: error });
        }
        signatures.set(key, JSON.stringify([...argumentsByName].sort().map(([arg, types]) => [arg, [...types].sort()])));
      } else if (value && !Array.isArray(value) && typeof value === 'object') {
        visit(value, key + '.');
      } else {
        throw new Error(language + ' ' + key + ' must be a message or object');
      }
    }
  }

  visit(messages);
  return signatures;
}

const source = collectMessages('zh-CN');
const english = collectMessages('en');
const keys = new Set([...source.keys(), ...english.keys()]);
for (const key of keys) {
  if (source.get(key) !== english.get(key)) {
    console.error('Translation key or ICU arguments differ: ' + key);
    process.exitCode = 1;
  }
}
if (!process.exitCode) console.log('Validated ' + keys.size + ' keys and ICU arguments in zh-CN and en.');
