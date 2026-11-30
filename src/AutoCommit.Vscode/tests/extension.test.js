'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const { createRequire } = require('node:module');
const { runInNewContext } = require('node:vm');

const extensionPath = path.resolve(__dirname, '..');
const extensionFile = path.join(extensionPath, 'extension.js');
const loadFromExtension = createRequire(extensionFile);
const stageAction = '暂存全部并生成';

function deferred() {
  let resolve;
  const promise = new Promise(complete => { resolve = complete; });
  return { promise, resolve };
}

function git(root, ...args) {
  return execFileSync('git', args, { cwd: root, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
}

async function createRepository(t) {
  const temp = await fs.realpath(os.tmpdir());
  const root = await fs.mkdtemp(path.join(temp, 'autocommit-command-'));
  t.after(async () => {
    assert.equal(path.dirname(await fs.realpath(root)), temp);
    assert.ok(path.basename(root).startsWith('autocommit-command-'));
    await fs.rm(root, { recursive: true, force: true });
  });
  git(root, 'init');
  await fs.writeFile(path.join(root, 'changed.txt'), 'original\n');
  await fs.writeFile(path.join(root, 'deleted.txt'), 'delete me\n');
  await fs.writeFile(path.join(root, '.gitignore'), 'ignored.txt\n');
  git(root, 'add', '--all');
  git(root, '-c', 'user.name=AutoCommit Test', '-c', 'user.email=autocommit@example.test',
    '-c', 'commit.gpgsign=false', '-c', 'core.hooksPath=.git/disabled-hooks', 'commit', '-m', 'baseline');
  return root;
}

async function createHost(root, { answer, initialText = '', secrets = { get: async () => undefined }, pick, input,
  multiRoot = false, coreOverrides = {}, modelScope = {}, onRequest } = {}) {
  const repo = { rootUri: { fsPath: root, scheme: 'file' }, inputBox: { value: initialText } };
  const repositories = multiRoot ? [{ rootUri: { fsPath: path.join(root, 'other'), scheme: 'file' }, inputBox: { value: '' } }, repo] : [repo];
  const gitApi = { repositories, getRepository: uri => repositories.find(item => item.rootUri.fsPath === uri.fsPath) };
  const commands = new Map();
  const executed = [];
  const warnings = [];
  const errors = [];
  const errorActions = [];
  const information = [];
  const requests = [];
  const authorization = [];
  const logs = [];
  const statuses = [];
  const settings = { baseUrl: 'https://example.test/v1', model: 'test-model', allowHttp: false, maxInputCharacters: 48000 };
  const vscode = {
    ProgressLocation: { Notification: 1 },
    Uri: { joinPath: (uri, ...parts) => ({ scheme: uri.scheme, fsPath: path.join(uri.fsPath, ...parts) }) },
    extensions: { getExtension: () => ({ activate: async () => ({ getAPI: () => gitApi }) }) },
    workspace: { getConfiguration: () => ({ get: key => settings[key], inspect: () => modelScope }),
      getWorkspaceFolder: uri => ({ uri }) },
    commands: {
      registerCommand: (name, run) => commands.set(name, run),
      executeCommand: (name, arg) => {
        const result = commands.get(name)?.(arg);
        executed.push({ name, arg, result });
        return result;
      }
    },
    window: {
      createOutputChannel: () => ({ info(message) { logs.push(message); }, show() { logs.push("已打开日志"); }, dispose() {} }),
      setStatusBarMessage: message => statuses.push(message),
      showQuickPick: async choices => choices.find(choice => choice.action === pick),
      showInputBox: async () => input,
      showWarningMessage: async (message, options, action) => {
        warnings.push({ message, modal: options?.modal, action });
        return answer?.(action);
      },
      showErrorMessage: async (message, ...actions) => {
        errors.push(message);
        errorActions.push(actions);
        return answer?.(...actions);
      },
      showInformationMessage: message => information.push(message),
      withProgress: (_options, run) => run({ report() {} }, {
        isCancellationRequested: false, onCancellationRequested: () => ({ dispose() {} })
      })
    }
  };
  const module = { exports: {} };
  runInNewContext(await fs.readFile(extensionFile, 'utf8'), {
    module, process, AbortController,
    require: id => {
      if (id === 'vscode') return vscode;
      if (id === './lib/core') return { ...loadFromExtension(id), ...coreOverrides };
      return loadFromExtension(id);
    },
    fetch: async (_url, options) => {
      authorization.push(options.headers.Authorization);
      requests.push(JSON.parse(JSON.parse(options.body).messages[1].content));
      await onRequest?.(requests.length);
      return { ok: true, json: async () => ({ choices: [{ message: { content: 'fix: 测试说明' } }] }) };
    }
  }, { filename: extensionFile });
  module.exports.activate({ extension: { packageJSON: { version: "0.6.5" } }, extensionPath, subscriptions: [], secrets });
  return { repo, repositories, vscode, commands, settings, executed, warnings, errors, errorActions, information,
    requests, authorization, logs, statuses, get text() { return repo.inputBox.value; } };
}

async function runGenerate(root, options = {}) {
  const host = await createHost(root, options);
  await host.commands.get(options.command || 'autocommit.generate')(options.multiRoot ? host.repo : undefined);
  return host;
}

test('多仓库示例测试只发送固定差异，日志可独立打开', async t => {
  const root = await createRepository(t);
  await fs.writeFile(path.join(root, 'changed.txt'), 'private_marker');
  git(root, 'add', 'changed.txt');
  const result = await runGenerate(root, { command: 'autocommit.testGeneration', multiRoot: true, initialText: '已有说明' });
  assert.deepEqual(result.errors, []);
  assert.equal(result.text, '已有说明');
  assert.equal(result.requests.length, 1);
  assert.match(result.requests[0].stagedDiff, /const retries = 2/);
  assert.doesNotMatch(result.requests[0].stagedDiff, /private_marker/);
  const opened = await runGenerate(root, { command: 'autocommit.showLog' });
  assert.ok(opened.logs.includes('已打开日志'));
  assert.equal(opened.requests.length, 0);
});

test('确认后暂存全部变更并生成说明，忽略文件和 HEAD 保持原样', async t => {
  const root = await createRepository(t);
  const head = git(root, 'rev-parse', 'HEAD');
  await fs.writeFile(path.join(root, 'changed.txt'), 'changed_marker\n');
  await fs.unlink(path.join(root, 'deleted.txt'));
  await fs.writeFile(path.join(root, 'added.txt'), 'added_marker\n');
  await fs.writeFile(path.join(root, 'ignored.txt'), 'ignored_marker\n');
  const result = await runGenerate(root, { answer: action => action === stageAction ? action : undefined });

  assert.deepEqual(result.errors, []);
  assert.match(result.logs.join('\n'), /生成后校验/);
  assert.ok(!result.logs.includes('已打开日志'));
  assert.deepEqual(result.information, []);
  assert.match(result.statuses[0], /已填入提交说明/);
  assert.match(result.logs.join('\n'), /Token/);
  assert.doesNotMatch(result.logs.join('\n'), /added_marker|changed_marker|测试说明/);
  assert.deepEqual(result.warnings.map(warning => warning.action), [stageAction]);
  assert.ok(result.warnings[0].modal);
  assert.equal(result.text, 'fix: 测试说明');
  assert.equal(result.requests.length, 1);
  assert.match(result.requests[0].stagedDiff, /changed_marker/);
  assert.match(result.requests[0].stagedDiff, /added_marker/);
  assert.doesNotMatch(result.requests[0].stagedDiff, /ignored_marker/);
  assert.deepEqual(git(root, 'diff', '--cached', '--name-status').split(/\r?\n/), [
    'A\tadded.txt', 'M\tchanged.txt', 'D\tdeleted.txt'
  ]);
  assert.equal(git(root, 'rev-parse', 'HEAD'), head);
});

test('取消全部暂存时保留索引和原说明，有暂存内容时直接生成', async t => {
  const root = await createRepository(t);
  await fs.writeFile(path.join(root, 'changed.txt'), 'staged_marker\n');
  await fs.writeFile(path.join(root, 'unstaged.txt'), 'untracked_marker\n');
  const cancelled = await runGenerate(root, { initialText: '原说明' });
  assert.deepEqual(cancelled.warnings.map(warning => warning.action), [stageAction]);
  assert.equal(cancelled.text, '原说明');
  assert.equal(cancelled.requests.length, 0);
  assert.equal(git(root, 'diff', '--cached', '--name-only'), '');

  git(root, 'add', 'changed.txt');
  await fs.writeFile(path.join(root, 'changed.txt'), 'unstaged_marker\n');
  const result = await runGenerate(root);
  assert.deepEqual(result.errors, []);
  assert.deepEqual(result.warnings, []);
  assert.equal(result.text, 'fix: 测试说明');
  assert.equal(result.requests.length, 1);
  assert.match(result.requests[0].stagedDiff, /staged_marker/);
  assert.doesNotMatch(result.requests[0].stagedDiff, /\b(?:unstaged|untracked)_marker/);
  assert.equal(git(root, 'diff', '--cached', '--name-only'), 'changed.txt');

  const replacement = await runGenerate(root, { initialText: '原说明' });
  assert.deepEqual(replacement.warnings.map(warning => warning.action), ['替换现有说明']);
  assert.equal(replacement.text, '原说明');
});

test('干净仓库没有暂存确认，也不请求模型', async t => {
  const root = await createRepository(t);
  await fs.writeFile(path.join(root, 'ignored.txt'), 'ignored_marker\n');
  const result = await runGenerate(root);
  assert.deepEqual(result.errors, []);
  assert.deepEqual(result.warnings, []);
  assert.equal(result.requests.length, 0);
  assert.match(result.information[0], /没有可生成/);
});

test('确认期间出现暂存项时保留用户的暂存范围', async t => {
  const root = await createRepository(t);
  await fs.writeFile(path.join(root, 'changed.txt'), 'manual_stage\n');
  await fs.writeFile(path.join(root, 'unstaged.txt'), 'keep_unstaged\n');
  const result = await runGenerate(root, { answer: (action, log) => {
    if (action === stageAction) git(root, 'add', 'changed.txt');
    return log || action;
  } });
  assert.match(result.errors[0], /Git 状态发生变化/);
  assert.ok(result.logs.includes('已打开日志'));
  assert.equal(result.requests.length, 0);
  assert.equal(git(root, 'diff', '--cached', '--name-only'), 'changed.txt');
});

test('通过命令保存共享凭据、覆盖、停用认证和恢复共享', async t => {
  const first = await createRepository(t);
  const second = await createRepository(t);
  const data = new Map();
  const secrets = { get: id => data.get(id), store: (id, value) => data.set(id, value), delete: id => data.delete(id) };
  const configure = async (root, pick, input) => {
    const result = await runGenerate(root, { secrets, command: 'autocommit.setApiKey', pick, input });
    assert.deepEqual(result.errors, []);
  };
  const header = async root => {
    const result = await runGenerate(root, { secrets, command: 'autocommit.testGeneration' });
    assert.deepEqual(result.errors, []);
    assert.equal(result.requests.length, 1);
    return result.authorization[0];
  };
  await configure(first, 'shared', 'test-shared');
  assert.equal(await header(second), 'Bearer test-shared');
  await configure(second, 'project', 'test-project');
  assert.equal(await header(first), 'Bearer test-shared');
  assert.equal(await header(second), 'Bearer test-project');
  await configure(second, 'anonymous');
  assert.equal(await header(second), undefined);
  await configure(second, 'inherit');
  assert.equal(await header(second), 'Bearer test-shared');
  await fs.mkdir(path.join(second, '.auto'));
  await fs.writeFile(path.join(second, '.auto', 'model.json'), JSON.stringify({ BaseUrl: 'https://example.test/other', Model: 'test' }));
  assert.equal(await header(second), undefined);
});

test('旧版仓库 Key 优先，损坏的项目记录不会回退到共享账号', async () => {
  const { credentialIds, readCredential, saveCredential } = require('../lib/credentials');
  const { createHash } = require('node:crypto');
  const root = path.resolve('legacy-project');
  const address = 'https://example.test/v1';
  const ids = credentialIds(root, address + '/');
  const directory = process.platform === 'win32' ? root.toUpperCase() : root;
  const legacy = 'api-key:' + createHash('sha256').update(directory + '\n' + address).digest('hex');
  const data = new Map([[legacy, 'old-project'], [ids.shared, 'shared-test']]);
  const secrets = { get: id => data.get(id), store: (id, value) => data.set(id, value), delete: id => data.delete(id) };
  assert.deepEqual(await readCredential(secrets, ids), { scope: 'project', value: 'old-project' });
  data.set(ids.project, 'invalid-record');
  await assert.rejects(readCredential(secrets, ids), /项目凭据无法读取/);
  await saveCredential(secrets, ids, 'inherit');
  assert.deepEqual(await readCredential(secrets, ids), { scope: 'shared', value: 'shared-test' });
  assert.equal(data.has(legacy), false);
});

test('同仓库从读取到草稿确认只生成一次，其他仓库可同时生成', { timeout: 15000 }, async () => {
  const first = path.join(extensionPath, 'tests', 'repo-a');
  const second = path.join(extensionPath, 'tests', 'repo-b');
  const reading = deferred();
  const resume = deferred();
  const confirming = deferred();
  const keepDraft = deferred();
  let firstRead = true;
  const host = await createHost(first, {
    initialText: '旧稿',
    coreOverrides: { async readGitSnapshot(root) {
      if (root === first && firstRead) {
        firstRead = false;
        reading.resolve();
        await resume.promise;
      }
      return { root, files: ['changed.txt'], diff: '+staged', fingerprint: 'stable' };
    } },
    answer(action) {
      if (action === '替换现有说明') { confirming.resolve(); return keepDraft.promise; }
    }
  });
  const other = { rootUri: { fsPath: second, scheme: 'file' }, inputBox: { value: '' } };
  host.repositories.push(other);
  const generate = host.commands.get('autocommit.generate');
  const active = generate(host.repo);
  await reading.promise;
  await generate(host.repo);
  await generate(other);
  assert.equal(other.inputBox.value, 'fix: 测试说明');
  assert.equal(host.requests.length, 1);
  resume.resolve();
  await confirming.promise;
  await generate(host.repo);
  keepDraft.resolve(undefined);
  await active;
  assert.equal(host.statuses.filter(message => message.includes('已有生成任务')).length, 2);
  assert.equal(host.requests.length, 2);
  assert.equal(host.text, '旧稿');
  assert.deepEqual(host.errors, []);
});

test('首次读取的进度包含仓库，可中止 Git 读取并立即再次生成', async t => {
  const root = await createRepository(t);
  await fs.writeFile(path.join(root, 'changed.txt'), 'staged\n');
  git(root, 'add', 'changed.txt');
  const { readGitSnapshot } = require('../lib/core');
  let cancel, options, firstRead = true, disposed = 0;
  const phases = [];
  const host = await createHost(root, { initialText: '旧稿', coreOverrides: {
    readGitSnapshot(directory, args) {
      const result = readGitSnapshot(directory, args);
      if (firstRead) {
        firstRead = false;
        assert.match(phases[0], /读取 Git 暂存/);
        cancel();
        assert.ok(args.signal.aborted);
      }
      return result;
    }
  } });
  host.vscode.window.withProgress = (opts, run) => {
    options = opts;
    return run({ report: item => phases.push(item.message) }, {
      onCancellationRequested(listener) { cancel = listener; return { dispose() { disposed++; } }; }
    });
  };
  const generate = host.commands.get('autocommit.generate');
  await generate();
  assert.ok(options.cancellable && options.title.includes(path.basename(root)));
  assert.match(host.information[0], /已取消/);
  assert.deepEqual(host.errors, []);
  assert.equal(host.requests.length, 0);
  assert.equal(host.text, '旧稿');
  assert.equal(disposed, 1);
  host.repo.inputBox.value = '';
  await generate();
  assert.equal(host.requests.length, 1);
  assert.equal(host.text, 'fix: 测试说明');
});

test('模型缺失时打开生效的项目文件或编辑器设置，配置文件未覆盖 Model 时使用编辑器来源', async t => {
  const root = await createRepository(t);
  const configPath = path.join(root, '.auto', 'model.json');
  await fs.mkdir(path.dirname(configPath));
  const cases = [
    { config: { Model: '' }, model: 'default', action: '打开项目模型配置', command: 'vscode.open', file: configPath },
    { config: {}, scope: { workspaceValue: '' }, action: '打开模型设置', command: 'workbench.action.openWorkspaceSettings' },
    { config: {}, scope: { workspaceFolderValue: '' }, action: '打开模型设置', command: 'vscode.open', file: path.join(root, '.vscode', 'settings.json') },
    { action: '打开模型设置', command: 'workbench.action.openSettings' }
  ];
  for (const item of cases) {
    if (item.config) await fs.writeFile(configPath, JSON.stringify(item.config));
    else await fs.unlink(configPath);
    const host = await createHost(root, { modelScope: item.scope, answer: () => item.action,
      coreOverrides: { readGitSnapshot: async () => ({ root, files: ['changed.txt'], diff: '+staged' }) } });
    host.settings.model = item.model || '';
    await host.commands.get('autocommit.generate')();
    await new Promise(resolve => setImmediate(resolve));
    assert.deepEqual(host.errorActions, [[item.action, '查看日志']]);
    assert.equal(host.executed[0].name, item.command);
    if (item.file) assert.equal(host.executed[0].arg.fsPath, item.file);
    else assert.equal(host.executed[0].arg, '@id:autocommit.model');
    assert.equal(host.requests.length, 0);
  }
});

test('快照变化后保留草稿，重新生成固定使用原仓库最新暂存内容', async t => {
  const root = await createRepository(t);
  const file = path.join(root, 'changed.txt');
  await fs.writeFile(file, 'first_marker');
  git(root, 'add', 'changed.txt');
  const host = await createHost(root, { multiRoot: true, initialText: '审核中的草稿',
    async onRequest(count) {
      if (count === 1) { await fs.writeFile(file, 'second_marker'); git(root, 'add', 'changed.txt'); }
    }
  });
  const chooseRecovery = deferred();
  host.vscode.window.showErrorMessage = (message, ...actions) => {
    assert.match(message, /暂存内容或分支发生变化/);
    assert.deepEqual(actions, ['重新生成', '查看日志']);
    return chooseRecovery.promise;
  };
  await host.commands.get('autocommit.generate')(host.repo);
  assert.equal(host.text, '审核中的草稿');
  assert.equal(host.requests.length, 1);
  chooseRecovery.resolve('重新生成');
  await new Promise(resolve => setImmediate(resolve));
  assert.equal(host.executed[0].name, 'autocommit.generate');
  assert.equal(host.executed[0].arg.rootUri, host.repo.rootUri);
  await host.executed[0].result;
  assert.equal(host.requests.length, 2);
  assert.match(host.requests[1].stagedDiff, /second_marker/);
  assert.doesNotMatch(host.requests[1].stagedDiff, /first_marker/);
  assert.equal(host.text, '审核中的草稿');
  assert.deepEqual(host.warnings.map(item => item.action), ['替换现有说明']);
});

test('替换确认期间暂存内容或草稿被修改，接受替换也保留最新草稿', async () => {
  const root = path.join(extensionPath, 'tests', 'repo');
  for (const change of ['index', 'draft']) {
    let fingerprint = 'initial';
    const host = await createHost(root, { initialText: '原稿', coreOverrides: {
      readGitSnapshot: async () => ({ root, files: ['a.js'], diff: '+staged', fingerprint })
    }, answer(action) {
      if (action !== '替换现有说明') return;
      if (change === 'index') fingerprint = 'restaged';
      else host.repo.inputBox.value = '刚编辑的草稿';
      return action;
    } });
    await host.commands.get('autocommit.generate')();
    assert.equal(host.requests.length, 1);
    if (change === 'index') {
      assert.equal(host.text, '原稿');
      assert.deepEqual(host.errorActions, [['重新生成', '查看日志']]);
    } else {
      assert.equal(host.text, '刚编辑的草稿');
      assert.match(host.information[0], /已保留最新内容/);
    }
  }
});
