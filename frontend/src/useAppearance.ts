import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from './api';

type Appearance = { theme: 'system' | 'light' | 'dark'; scale: number };

export function useAppearance() {
  const client = useQueryClient();
  const preference = useQuery({ queryKey: ['user-theme'], queryFn: () => api<Appearance>('/user-theme') });
  const save = useMutation({
    mutationFn: (change: Partial<Appearance>) => api<Appearance>('/user-theme', 'PUT', change),
    onSuccess: value => client.setQueryData(['user-theme'], value),
  });
  return { preference, save };
}
