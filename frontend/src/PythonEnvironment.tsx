import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { Card } from '@/components/ui/card';
import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api, pickFile } from './api';

interface EnvironmentStatus {
  exists: boolean;
  ready: boolean;
  pythonVersion: string;
  interpreter: string;
  environmentPath: string;
}
interface CommandResult {
  exitCode: number;
  output: string;
}

export function PythonEnvironment({ reviewMode }: { reviewMode?: boolean }) {
  const client = useQueryClient();
  const project = useQuery({
    queryKey: ['project'],
    queryFn: () => api<{ path: string | null; isJsonWorkflow: boolean }>('/project'),
  });
  const canUseRuntime = Boolean(project.data?.path && !project.data.isJsonWorkflow && !reviewMode);
  const status = useQuery({
    queryKey: ['python-environment'],
    enabled: canUseRuntime,
    queryFn: () => api<EnvironmentStatus>('/python-environment'),
  });
  const requirementsQuery = useQuery({
    queryKey: ['python-requirements'],
    queryFn: () => api<{ content: string }>('/python-environment/requirements'),
  });
  const [requirements, setRequirements] = useState('');
  const [packageName, setPackageName] = useState('');
  const [command, setCommand] = useState('python --version');
  const [output, setOutput] = useState('');
  const [working, setWorking] = useState(false);
  const [sourceInterpreter, setSourceInterpreter] = useState('');
  useEffect(() => {
    if (requirementsQuery.data) setRequirements(requirementsQuery.data.content);
  }, [requirementsQuery.data]);
  const refresh = async () => {
    await Promise.all([
      client.invalidateQueries({ queryKey: ['python-environment'] }),
      client.invalidateQueries({ queryKey: ['python-requirements'] }),
    ]);
  };
  const run = async (
    label: string,
    task: () => Promise<CommandResult | EnvironmentStatus | void>,
  ) => {
    setWorking(true);
    setOutput(`${label}…`);
    try {
      const result = await task();
      setOutput(
        result && 'output' in result
          ? `${result.output}\nExit code: ${result.exitCode}`
          : `${label} completed.`,
      );
      await refresh();
    } catch (error) {
      setOutput((error as Error).message);
    } finally {
      setWorking(false);
    }
  };
  const env = status.data;
  return (
    <section className="python-environment-page">
      <Card className="workspace-card python-env-card">
        <div className="python-env-status">
          <span className={`status-dot ${env?.ready ? 'completed' : 'failed'}`} />
          <div>
            <strong>
              {env?.ready
                ? `Ready · ${env.pythonVersion}`
                : env?.exists
                  ? 'Environment needs attention'
                  : 'Not set up on this machine'}
            </strong>
            <small>{env?.environmentPath ?? (reviewMode ? 'Trust this workflow to use Python.' : project.data?.path ? 'Checking environment…' : 'Save the project to create .venv beside the .inco file.')}</small>
          </div>
        </div>
        <div className="python-env-actions">
          <Input
            aria-label="Source Python executable"
            placeholder="Python executable (optional; newest installed by default)"
            value={sourceInterpreter}
            onChange={(event) => setSourceInterpreter(event.target.value)}
            disabled={working || !canUseRuntime}
          />
          <Button
            type="button"
            variant="outline"
            disabled={working || !canUseRuntime}
            onClick={() =>
              void pickFile().then((path) => {
                if (path) setSourceInterpreter(path);
              })
            }
          >
            Browse…
          </Button>
          {!env?.exists && (
            <Button
              disabled={working || !canUseRuntime}
              onClick={() =>
                void run('Creating environment', () =>
                  api<EnvironmentStatus>('/python-environment/setup', 'POST', {
                    sourceInterpreter: sourceInterpreter.trim() || null,
                  }),
                )
              }
            >
              Create .venv
            </Button>
          )}
          {env?.exists && (
            <Button
              variant="outline"
              disabled={working || !canUseRuntime}
              onClick={() =>
                void run('Recreating environment', () =>
                  api<EnvironmentStatus>('/python-environment/recreate', 'POST', {
                    sourceInterpreter: sourceInterpreter.trim() || null,
                  }),
                )
              }
            >
              Recreate .venv
            </Button>
          )}
          {env?.ready && (
            <Button
              variant="outline"
              disabled={working || !canUseRuntime}
              onClick={() =>
                void run('Installing requirements', () =>
                  api<CommandResult>('/python-environment/sync', 'POST', {}),
                )
              }
            >
              Install requirements
            </Button>
          )}
        </div>
        <small>
          The .venv folder sits beside the .inco file. Create it with Python 3.11 or newer, then install the project requirements.
        </small>
      </Card>
      <div className="python-env-grid">
        <Card className="workspace-card python-env-card">
          <h2>Project requirements</h2>
          <p>The package list is saved inside the .inco file. Install it separately after creating the environment.</p>
          <Textarea
            aria-label="Python requirements"
            value={requirements}
            onChange={(event) => setRequirements(event.target.value)}
            placeholder={'pandas==2.2.3\nrequests>=2.32'}
            spellCheck={false}
          />
          <div className="python-env-actions">
            <Button
              disabled={working || !requirementsQuery.data || requirements === requirementsQuery.data.content}
              onClick={() => void run('Saving requirements', () =>
                api('/python-environment/requirements', 'PUT', { content: requirements }))}
            >
              Save requirements
            </Button>
          </div>
          <div className="package-install">
            <Input
              aria-label="Package name"
              placeholder="Package, e.g. pandas==2.2.3"
              value={packageName}
              onChange={(event) => setPackageName(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === 'Enter' && canUseRuntime && env?.ready && !working && packageName.trim())
                  void run('Installing package', () =>
                    api<CommandResult>('/python-environment/install', 'POST', {
                      package: packageName,
                    }),
                  );
              }}
            />
            <Button
              variant="outline"
              disabled={working || !canUseRuntime || !env?.ready || !packageName.trim()}
              onClick={() =>
                void run('Installing package', async () => {
                  const result = await api<CommandResult>('/python-environment/install', 'POST', {
                    package: packageName,
                  });
                  setPackageName('');
                  await refresh();
                  return result;
                })
              }
            >
              Install package
            </Button>
          </div>
        </Card>
        <Card className="workspace-card python-env-card">
          <h2>Project terminal</h2>
          <p>Commands run in the project folder with .venv first on PATH.</p>
          <form
            className="python-terminal-form"
            onSubmit={(event) => {
              event.preventDefault();
              void run('Running command', () =>
                api<CommandResult>('/python-environment/terminal', 'POST', { command }),
              );
            }}
          >
            <Input
              aria-label="Terminal command"
              value={command}
              onChange={(event) => setCommand(event.target.value)}
              disabled={!env?.ready || working}
            />
            <Button disabled={!env?.ready || working || !command.trim()}>Run</Button>
          </form>
          <pre className="python-terminal-output">
            {output || 'Command output will appear here.'}
          </pre>
        </Card>
      </div>
    </section>
  );
}
